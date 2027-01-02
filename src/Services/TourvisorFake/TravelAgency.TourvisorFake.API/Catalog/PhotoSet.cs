using System.Text.Json;

namespace TravelAgency.TourvisorFake.API.Catalog;

internal static class PhotoSet
{
    public static readonly string[] HolidayTypes =
    [
        "пляжи",
        "горнолыжные курорты",
        "города",
        "природа",
        "санатории"
    ];

    public static string ResolveDirectory(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured))
            return Path.GetFullPath(configured);

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "assets", "hotel-photos");
            if (File.Exists(Path.Combine(candidate, "manifest.json")))
                return candidate;
            dir = dir.Parent;
        }

        dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "assets", "hotel-photos");
            if (File.Exists(Path.Combine(candidate, "manifest.json")))
                return candidate;
            dir = dir.Parent;
        }

        throw new InvalidOperationException("Не найден набор фото отелей assets/hotel-photos.");
    }

    public static PhotoIndex Load(string setDirectory)
    {
        var manifestPath = Path.Combine(setDirectory, "manifest.json");
        var manifest = JsonSerializer.Deserialize<ManifestFile>(
            File.ReadAllText(manifestPath),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("Манифест фото не читается.");

        var entries = manifest.Files ?? [];
        var byName = new Dictionary<string, PhotoManifestEntry>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.FileName))
                throw new InvalidOperationException("В манифесте есть запись без имени файла.");
            if (!byName.TryAdd(entry.FileName, entry))
                throw new InvalidOperationException("Повтор имени файла в манифесте: " + entry.FileName);
        }

        return new PhotoIndex
        {
            SetDirectory = setDirectory,
            Entries = entries,
            ByFileName = byName
        };
    }

    public static IReadOnlyList<string> SelectPhotos(PhotoIndex photos, int seed, int hotelId, string holidayType, string photoRegion)
    {
        var group = photos.Entries.Where(e => e.HolidayType == holidayType).ToList();
        if (group.Count == 0)
            throw new InvalidOperationException("В наборе нет фото группы " + holidayType);

        var own = group.Where(e => string.Equals(e.Region, photoRegion, StringComparison.OrdinalIgnoreCase)).ToList();
        var others = group.Where(e => !string.Equals(e.Region, photoRegion, StringComparison.OrdinalIgnoreCase)).ToList();

        var count = 5 + StableHash.Mod(seed, "photos:" + hotelId, 6);
        var selected = new List<PhotoManifestEntry>();

        void TakeFrom(List<PhotoManifestEntry> source, int need)
        {
            if (need <= 0 || source.Count == 0)
                return;
            var start = StableHash.Mod(seed, "pick:" + hotelId + ":" + source[0].HolidayType, source.Count);
            for (var i = 0; i < source.Count && selected.Count < count && need > 0; i++)
            {
                var entry = source[(start + i) % source.Count];
                if (selected.Any(s => s.FileName == entry.FileName))
                    continue;
                selected.Add(entry);
                need--;
            }
        }

        if (own.Count >= 5)
            TakeFrom(own, count);
        else
        {
            TakeFrom(own, own.Count);
            TakeFrom(others, count - selected.Count);
        }

        if (selected.Count < 5)
            TakeFrom(group, 5 - selected.Count);

        if (!selected.Any(e => string.Equals(e.Kind, "real", StringComparison.OrdinalIgnoreCase)))
        {
            var real = group.FirstOrDefault(e => string.Equals(e.Kind, "real", StringComparison.OrdinalIgnoreCase));
            if (real is not null)
            {
                if (selected.Count == 0)
                    selected.Add(real);
                else
                    selected[^1] = real;
            }
        }

        return selected.Select(e => e.FileName).Distinct(StringComparer.Ordinal).Take(10).ToArray();
    }

    private sealed class ManifestFile
    {
        public List<PhotoManifestEntry>? Files { get; set; }
    }
}
