using System.Security.Cryptography;
using System.Text.Json;
using SixLabors.ImageSharp;

namespace TravelAgency.Media.UnitTests.HotelPhotos;

/// <summary>
/// Офлайн-проверка набора фото отелей: только локальные файлы и манифест, без сети.
/// </summary>
public static class HotelPhotoSetChecker
{
    public const int ExpectedCount = 300;
    public const int MinRealTotal = 60;
    public const int MinRealPerGroup = 12;
    public const double MinRealSharePerGroup = 0.20;
    public const int SoftTargetBytes = 300 * 1024;
    public const int MaxFileBytes = 1 * 1024 * 1024;
    public const long MaxSetBytes = 80L * 1024 * 1024;

    public static readonly string[] HolidayTypes =
    [
        "пляжи",
        "горнолыжные курорты",
        "города",
        "природа",
        "санатории"
    ];

    private static readonly HashSet<string> AttributionRequired = new(StringComparer.OrdinalIgnoreCase)
    {
        "CC BY 4.0",
        "CC BY 3.0",
        "CC BY 2.5",
        "CC BY 2.0",
        "CC BY-SA 4.0",
        "CC BY-SA 3.0",
        "CC BY-SA 2.0",
        "CC BY-SA 2.5"
    };

    private static readonly HashSet<string> AttributionOptional = new(StringComparer.OrdinalIgnoreCase)
    {
        "CC0",
        "CC0 1.0",
        "CC0-1.0",
        "Public Domain",
        "PD",
        "собственная генерация"
    };

    private static readonly Dictionary<string, string> ExpectedLicenseUrls = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CC BY 4.0"] = "https://creativecommons.org/licenses/by/4.0/",
        ["CC BY 3.0"] = "https://creativecommons.org/licenses/by/3.0/",
        ["CC BY 2.5"] = "https://creativecommons.org/licenses/by/2.5/",
        ["CC BY 2.0"] = "https://creativecommons.org/licenses/by/2.0/",
        ["CC BY-SA 4.0"] = "https://creativecommons.org/licenses/by-sa/4.0/",
        ["CC BY-SA 3.0"] = "https://creativecommons.org/licenses/by-sa/3.0/",
        ["CC BY-SA 2.5"] = "https://creativecommons.org/licenses/by-sa/2.5/",
        ["CC BY-SA 2.0"] = "https://creativecommons.org/licenses/by-sa/2.0/",
        ["CC0"] = "https://creativecommons.org/publicdomain/zero/1.0/",
        ["CC0 1.0"] = "https://creativecommons.org/publicdomain/zero/1.0/",
        ["CC0-1.0"] = "https://creativecommons.org/publicdomain/zero/1.0/",
        ["Public Domain"] = "https://creativecommons.org/publicdomain/mark/1.0/",
        ["PD"] = "https://creativecommons.org/publicdomain/mark/1.0/"
    };

    public static string DefaultSetDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "assets", "hotel-photos");
            if (Directory.Exists(candidate) || File.Exists(Path.Combine(dir.FullName, "TravelAgency.sln")))
                return candidate;
            dir = dir.Parent;
        }

        throw new InvalidOperationException("Не найден корень репозитория для набора фото отелей.");
    }

    public static HotelPhotoSetReport Check(string setDirectory)
    {
        var errors = new List<string>();
        var manifestPath = Path.Combine(setDirectory, "manifest.json");
        if (!File.Exists(manifestPath))
        {
            errors.Add("Нет файла manifest.json.");
            return HotelPhotoSetReport.Failed(errors);
        }

        HotelPhotoManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<HotelPhotoManifest>(
                File.ReadAllText(manifestPath),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (Exception ex)
        {
            errors.Add("Манифест не читается: " + ex.Message);
            return HotelPhotoSetReport.Failed(errors);
        }

        if (manifest?.Files is null)
        {
            errors.Add("В манифесте нет списка files.");
            return HotelPhotoSetReport.Failed(errors);
        }

        if (manifest.Files.Count != ExpectedCount)
            errors.Add($"В манифесте {manifest.Files.Count} записей, ожидается {ExpectedCount}.");

        var filesDir = Path.Combine(setDirectory, "files");
        if (!Directory.Exists(filesDir))
            errors.Add("Нет каталога files.");

        var names = new HashSet<string>(StringComparer.Ordinal);
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        var realByGroup = HolidayTypes.ToDictionary(g => g, _ => 0, StringComparer.Ordinal);
        var totalByGroup = HolidayTypes.ToDictionary(g => g, _ => 0, StringComparer.Ordinal);
        var realRegions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var realCount = 0;
        var generatedCount = 0;
        long totalBytes = 0;

        foreach (var entry in manifest.Files)
        {
            CheckRequiredFields(entry, errors);

            if (string.IsNullOrWhiteSpace(entry.FileName))
                continue;

            if (!names.Add(entry.FileName))
                errors.Add($"Повтор имени файла: {entry.FileName}.");

            var path = Path.Combine(filesDir, entry.FileName);
            if (!File.Exists(path))
            {
                errors.Add($"Нет файла {entry.FileName}.");
                continue;
            }

            var bytes = File.ReadAllBytes(path);
            totalBytes += bytes.Length;
            if (bytes.Length == 0)
                errors.Add($"Пустой файл {entry.FileName}.");
            if (bytes.Length > MaxFileBytes)
                errors.Add($"Файл {entry.FileName} больше 1 МиБ.");

            try
            {
                var info = Image.Identify(bytes);
                if (info is null)
                    errors.Add($"Файл {entry.FileName} не читается как изображение.");
                else
                {
                    var format = info.Metadata.DecodedImageFormat?.Name;
                    if (format is not ("JPEG" or "PNG" or "WEBP" or "GIF"))
                        errors.Add($"Файл {entry.FileName} имеет недопустимый формат {format}.");
                }
            }
            catch (Exception)
            {
                errors.Add($"Файл {entry.FileName} не читается как JPEG, PNG, WebP или GIF.");
            }

            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            if (hashes.TryGetValue(hash, out var other))
                errors.Add($"Одинаковое содержимое у {other} и {entry.FileName}.");
            else
                hashes[hash] = entry.FileName;

            var group = entry.HolidayType ?? string.Empty;
            if (HolidayTypes.Contains(group, StringComparer.Ordinal))
            {
                totalByGroup[group]++;
                if (IsReal(entry))
                {
                    realByGroup[group]++;
                    realCount++;
                    if (!string.IsNullOrWhiteSpace(entry.Region))
                        realRegions.Add(entry.Region.Trim());
                }
            }

            if (IsGenerated(entry))
                generatedCount++;
        }

        if (Directory.Exists(filesDir))
        {
            foreach (var extra in Directory.GetFiles(filesDir))
            {
                var name = Path.GetFileName(extra);
                if (!names.Contains(name))
                    errors.Add($"Лишний файл набора без записи в манифесте: {name}.");
            }
        }

        if (totalBytes > MaxSetBytes)
            errors.Add($"Суммарный размер набора {totalBytes} байт больше 80 МиБ.");

        foreach (var group in HolidayTypes)
        {
            if (totalByGroup[group] == 0)
                errors.Add($"В наборе нет группы «{group}».");
            if (realByGroup[group] < MinRealPerGroup)
                errors.Add($"В группе «{group}» настоящих фото {realByGroup[group]}, нужно не меньше {MinRealPerGroup}.");
            if (totalByGroup[group] > 0
                && realByGroup[group] < totalByGroup[group] * MinRealSharePerGroup)
            {
                errors.Add($"В группе «{group}» настоящих фото меньше 20 %.");
            }
        }

        if (realCount < MinRealTotal)
            errors.Add($"Настоящих фото {realCount}, нужно не меньше {MinRealTotal}.");
        if (generatedCount < 1)
            errors.Add("В наборе нет сгенерированного изображения.");
        if (realRegions.Count < 2)
            errors.Add("Настоящие фото относятся меньше чем к двум регионам или странам.");

        return new HotelPhotoSetReport(
            errors.Count == 0,
            errors,
            manifest.Files.Count,
            realCount,
            generatedCount,
            totalBytes,
            realByGroup,
            totalByGroup,
            realRegions.ToArray());
    }

    public static bool IsReal(HotelPhotoManifestEntry entry) =>
        string.Equals(entry.Kind, "real", StringComparison.OrdinalIgnoreCase);

    public static bool IsGenerated(HotelPhotoManifestEntry entry) =>
        string.Equals(entry.Kind, "generated", StringComparison.OrdinalIgnoreCase);

    public static bool LicenseRequiresAttribution(string? license) =>
        !string.IsNullOrWhiteSpace(license) && AttributionRequired.Contains(license.Trim());

    public static bool RequiresExternalLicenseUrl(HotelPhotoManifestEntry entry) =>
        IsReal(entry) || (!IsGenerated(entry) && !string.Equals(entry.License?.Trim(), "собственная генерация", StringComparison.OrdinalIgnoreCase));

    private static void CheckLicenseUrl(HotelPhotoManifestEntry entry, string name, List<string> errors)
    {
        var generatedOwn = IsGenerated(entry)
            || string.Equals(entry.License?.Trim(), "собственная генерация", StringComparison.OrdinalIgnoreCase);
        if (generatedOwn)
        {
            if (!string.IsNullOrWhiteSpace(entry.LicenseUrl))
                errors.Add($"У {name} для собственной генерации не должно быть внешнего адреса лицензии.");
            return;
        }

        if (string.IsNullOrWhiteSpace(entry.LicenseUrl))
        {
            errors.Add($"У {name} пустой licenseUrl.");
            return;
        }

        if (!Uri.TryCreate(entry.LicenseUrl.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps)
        {
            errors.Add($"У {name} licenseUrl не абсолютный HTTPS-адрес.");
            return;
        }

        if (string.IsNullOrWhiteSpace(entry.License)
            || !ExpectedLicenseUrls.TryGetValue(entry.License.Trim(), out var expected))
        {
            errors.Add($"У {name} licenseUrl не указывает на текст лицензии {entry.License}.");
            return;
        }

        var actual = uri.GetLeftPart(UriPartial.Path);
        if (!actual.EndsWith('/'))
            actual += "/";
        if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            errors.Add($"У {name} licenseUrl не указывает на текст лицензии {entry.License}.");
    }

    private static void CheckRequiredFields(HotelPhotoManifestEntry entry, List<string> errors)
    {
        var name = string.IsNullOrWhiteSpace(entry.FileName) ? "(без имени)" : entry.FileName;
        if (string.IsNullOrWhiteSpace(entry.FileName))
            errors.Add("Запись без имени файла.");
        if (string.IsNullOrWhiteSpace(entry.Source))
            errors.Add($"У {name} пустой источник.");
        if (string.IsNullOrWhiteSpace(entry.License))
            errors.Add($"У {name} пустая лицензия.");
        if (string.IsNullOrWhiteSpace(entry.HolidayType))
            errors.Add($"У {name} пустой тип отдыха.");
        else if (!HolidayTypes.Contains(entry.HolidayType, StringComparer.Ordinal))
            errors.Add($"У {name} тип отдыха вне пяти групп: {entry.HolidayType}.");
        if (string.IsNullOrWhiteSpace(entry.Region))
            errors.Add($"У {name} пустой регион или страна.");
        if (entry.Attribution is null)
            errors.Add($"У {name} нет поля указания авторства.");
        if (LicenseRequiresAttribution(entry.License) && string.IsNullOrWhiteSpace(entry.Attribution))
            errors.Add($"У {name} лицензия требует указания авторства.");

        CheckLicenseUrl(entry, name, errors);

        if (IsReal(entry))
        {
            if (!Uri.TryCreate(entry.Source, UriKind.Absolute, out var uri)
                || uri.Scheme != Uri.UriSchemeHttps)
            {
                errors.Add($"У настоящего фото {name} источник не абсолютный HTTPS-адрес.");
            }
            else if (uri.Host.Contains("tourvisor", StringComparison.OrdinalIgnoreCase))
            {
                errors.Add($"У {name} источник ведёт на Tourvisor.");
            }
        }
        else if (IsGenerated(entry))
        {
            if (string.IsNullOrWhiteSpace(entry.CreationMethod))
                errors.Add($"У сгенерированного изображения {name} не указан способ создания.");
        }
        else
        {
            errors.Add($"У {name} неизвестный вид записи kind.");
        }

        if (!string.IsNullOrWhiteSpace(entry.License)
            && !AttributionRequired.Contains(entry.License.Trim())
            && !AttributionOptional.Contains(entry.License.Trim())
            && IsReal(entry))
        {
            errors.Add($"У настоящего фото {name} лицензия не из допустимого списка подготовленного набора: {entry.License}.");
        }
    }
}

public sealed class HotelPhotoManifest
{
    public List<HotelPhotoManifestEntry> Files { get; set; } = [];
}

public sealed class HotelPhotoManifestEntry
{
    public string FileName { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public string License { get; set; } = string.Empty;
    public string? LicenseUrl { get; set; }
    public string? Author { get; set; }
    public string? Attribution { get; set; }
    public string HolidayType { get; set; } = string.Empty;
    public string Region { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string? CreationMethod { get; set; }
}

public sealed record HotelPhotoSetReport(
    bool Ok,
    IReadOnlyList<string> Errors,
    int EntryCount,
    int RealCount,
    int GeneratedCount,
    long TotalBytes,
    IReadOnlyDictionary<string, int> RealByGroup,
    IReadOnlyDictionary<string, int> TotalByGroup,
    IReadOnlyList<string> RealRegions)
{
    public static HotelPhotoSetReport Failed(IReadOnlyList<string> errors) =>
        new(false, errors, 0, 0, 0, 0,
            new Dictionary<string, int>(),
            new Dictionary<string, int>(),
            []);
}
