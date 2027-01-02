using System.Text.Json;
using TravelAgency.TourvisorFake.API.Catalog;
using TravelAgency.TourvisorFake.API.Options;

namespace TravelAgency.TourvisorFake.UnitTests;

public sealed class FakeServerUnitTests
{
    [Fact]
    public void Tk1_SolutionContainsServiceAndTestProjects()
    {
        var root = RepoRoot();
        var sln = File.ReadAllText(Path.Combine(root, "TravelAgency.sln"));
        sln.Should().Contain("src\\Services\\TourvisorFake\\TravelAgency.TourvisorFake.API\\TravelAgency.TourvisorFake.API.csproj");
        sln.Should().Contain("TravelAgency.TourvisorFake.UnitTests.csproj");
        sln.Should().Contain("TravelAgency.TourvisorFake.IntegrationTests.csproj");
        Directory.Exists(Path.Combine(root, "src", "Services", "TourvisorFake")).Should().BeTrue();
    }

    [Fact]
    public void Tk5_RepositoryHasNoDefaultTokenOrMinioKeys()
    {
        var root = RepoRoot();
        var settings = File.ReadAllText(Path.Combine(root, "src", "Services", "TourvisorFake", "TravelAgency.TourvisorFake.API", "appsettings.json"));
        using var doc = JsonDocument.Parse(settings);
        doc.RootElement.GetProperty("TourvisorFake").GetProperty("Token").GetString().Should().BeNullOrEmpty();
        doc.RootElement.GetProperty("Storage").GetProperty("AccessKey").GetString().Should().BeNullOrEmpty();
        doc.RootElement.GetProperty("Storage").GetProperty("SecretKey").GetString().Should().BeNullOrEmpty();

        foreach (var file in Directory.GetFiles(Path.Combine(root, "src", "Services", "TourvisorFake", "TravelAgency.TourvisorFake.API"), "*.*", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                || file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
                continue;
            var text = File.ReadAllText(file);
            text.Should().NotContain("minioadmin");
            text.Should().NotContain("AKIA");
        }
    }

    [Fact]
    public void Tk67_ReducedCatalogFitsSupplierStorageLimits()
    {
        var photos = PhotoSet.Load(PhotoSet.ResolveDirectory(null));
        var catalog = CatalogBuilder.Build(new TourvisorFakeOptions { Profile = "Reduced", Seed = 596 }, photos);

        catalog.Countries.Should().Contain(c => c.Name == "Турция");
        catalog.Departures.Should().Contain(d => d.Name == "Москва");
        foreach (var name in catalog.Countries.Select(c => c.Name)
                     .Concat(catalog.Regions.Select(r => r.Name))
                     .Concat(catalog.Departures.Select(d => d.Name))
                     .Concat(catalog.Operators.Select(o => o.Name)))
        {
            name.Length.Should().BeLessThanOrEqualTo(128);
        }

        foreach (var hotel in catalog.Hotels)
        {
            hotel.Name.Length.Should().BeLessThanOrEqualTo(256);
            hotel.Id.ToString().Length.Should().BeLessThanOrEqualTo(64);
            foreach (var file in hotel.PhotoFiles)
            {
                var url = "http://tourvisor-fake:8080/photos/" + file;
                url.Length.Should().BeLessThanOrEqualTo(2048);
            }
        }

        catalog.Countries.Select(c => c.Id.ToString()).Should().OnlyContain(c => c.Length <= 64);
        catalog.Regions.Select(r => r.Id.ToString()).Should().OnlyContain(c => c.Length <= 64);
    }

    [Fact]
    public void DefaultBoundsMatchPublishedLimits()
    {
        var options = new TourvisorFakeOptions();
        options.MaxRequestBodyBytes.Should().Be(16 * 1024);
        options.RequestTimeoutSeconds.Should().Be(30);
        options.MinioTimeoutSeconds.Should().Be(15);
        options.MinioAttempts.Should().Be(3);
        options.StartupUploadTimeoutSeconds.Should().Be(120);
        options.MaxActiveSearches.Should().Be(200);
        options.DictionaryRateLimitPerMinute.Should().Be(120);
        options.SearchRateLimitPerMinute.Should().Be(300);
        options.FullFirstResultsMs.Should().Be(2000);
        options.FullCompletionMs.Should().Be(20000);
        options.ReducedFirstResultsMs.Should().Be(100);
        options.ReducedCompletionMs.Should().Be(500);
    }

    [Fact]
    public void Tk72_FullVolumeCasesAreMarkedOutOfOrdinaryCi()
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Services", "TourvisorFake", "TravelAgency.TourvisorFake.IntegrationTests", "FullProfileTests.cs"));
        text.Should().Contain("TOURVISOR_FAKE_FULL");
        text.Should().Contain("Tk38");
        text.Should().Contain("Tk40");
        text.Should().Contain("Tk73");
    }

    [Fact]
    public void Tk74_PhotoSetRemainsUnchanged()
    {
        var set = PhotoSet.ResolveDirectory(null);
        var files = Directory.GetFiles(Path.Combine(set, "files"));
        files.Should().HaveCount(300);
        var photos = PhotoSet.Load(set);
        photos.Entries.Should().HaveCount(300);
        foreach (var entry in photos.Entries)
        {
            var path = Path.Combine(set, "files", entry.FileName);
            File.Exists(path).Should().BeTrue();
            File.ReadAllBytes(path).Should().NotBeEmpty();
        }
    }

    [Fact]
    public void ResortCoordinatesMatchNamedPlaces()
    {
        Geography.Resorts.Should().HaveCount(1000);
        Near("Александрия", 31.20, 29.92);
        Near("Чианграй", 19.91, 99.83);
        Near("Дубай-Марина", 25.08, 55.14);
        Near("Измир", 38.42, 27.14);
        Near("Кортина-д-Ампеццо", 46.54, 12.14);
        Near("Анталья", 36.90, 30.71);
        Near("Фуджейра", 25.13, 56.33, 0.08);
        Near("Юлляс", 67.56, 24.23, 0.15);
    }

    [Fact]
    public void FullCatalogResortPointsStayInsideCountryAndDoNotCollide()
    {
        Geography.Resorts.Should().HaveCount(1000);
        Geography.Countries.Should().HaveCount(60);
        CountryBounds.Keys.Should().BeEquivalentTo(Geography.Countries.Select(c => c.Id));

        foreach (var resort in Geography.Resorts)
        {
            CountryBounds.Should().ContainKey(resort.CountryId);
            var box = CountryBounds[resort.CountryId];
            resort.Latitude.Should().BeInRange(box.MinLat, box.MaxLat, because: resort.Name);
            resort.Longitude.Should().BeInRange(box.MinLon, box.MaxLon, because: resort.Name);
        }

        var collisions = Geography.Resorts
            .GroupBy(r => (Lat: Math.Round(r.Latitude, 4), Lon: Math.Round(r.Longitude, 4)))
            .Where(g => g.Select(r => r.Id).Distinct().Count() > 1)
            .Select(g => g.Select(r => r.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray())
            .ToArray();

        foreach (var names in collisions)
        {
            SamePlaceAliases.Should().Contain(
                allowed => names.All(allowed.Contains) && names.Length <= allowed.Count,
                because: string.Join(", ", names));
        }
    }

    // min lat, max lat, min lon, max lon. Spain includes the Canaries, Portugal includes Madeira.
    private static readonly Dictionary<int, (double MinLat, double MaxLat, double MinLon, double MaxLon)> CountryBounds = new()
    {
        [1] = (35.8, 42.2, 25.6, 44.9),
        [2] = (22.0, 31.7, 24.7, 36.9),
        [3] = (5.6, 20.5, 97.3, 105.7),
        [4] = (22.6, 26.1, 51.5, 56.4),
        [5] = (-0.8, 7.2, 72.6, 73.8),
        [6] = (34.5, 35.8, 32.2, 34.7),
        [7] = (34.8, 41.8, 19.3, 29.7),
        [8] = (27.5, 43.9, -18.3, 4.4),
        [9] = (35.4, 47.1, 6.6, 18.6),
        [10] = (41.3, 51.2, -5.2, 9.7),
        [11] = (46.3, 49.1, 9.5, 17.2),
        [12] = (45.8, 47.9, 5.9, 10.5),
        [13] = (57.9, 71.2, 4.5, 31.2),
        [14] = (63.2, 66.6, -24.6, -13.4),
        [15] = (48.5, 51.1, 12.0, 18.9),
        [16] = (47.2, 55.1, 5.8, 15.1),
        [17] = (45.7, 48.6, 16.1, 22.9),
        [18] = (41.1, 70.0, 19.6, 180.0),
        [19] = (41.6, 70.0, -141.0, -52.6),
        [20] = (41.2, 44.3, 22.3, 28.7),
        [21] = (41.8, 43.6, 18.4, 20.4),
        [22] = (42.3, 46.6, 13.4, 19.5),
        [23] = (30.2, 37.6, 7.5, 11.6),
        [24] = (27.6, 36.0, -13.3, -0.9),
        [25] = (8.3, 23.4, 102.1, 109.5),
        [26] = (-11.0, 6.1, 95.0, 141.1),
        [27] = (5.9, 9.9, 79.6, 81.9),
        [28] = (6.5, 35.7, 68.1, 97.4),
        [29] = (19.8, 23.3, -85.0, -74.1),
        [30] = (17.5, 19.95, -72.0, -68.3),
        [31] = (14.5, 32.8, -118.5, -86.5),
        [32] = (17.6, 18.6, -78.4, -76.1),
        [33] = (-10.3, -3.7, 46.0, 56.3),
        [34] = (-20.6, -19.9, 57.2, 57.9),
        [35] = (-11.8, -0.9, 29.3, 40.5),
        [36] = (-4.8, 5.1, 33.9, 41.9),
        [37] = (-35.0, -22.1, 16.4, 32.9),
        [38] = (29.4, 33.4, 34.2, 35.9),
        [39] = (29.1, 33.4, 34.9, 39.3),
        [40] = (24.4, 26.2, 50.7, 51.7),
        [41] = (25.7, 26.4, 50.3, 50.7),
        [42] = (16.6, 26.5, 51.8, 60.0),
        [43] = (41.0, 43.6, 39.9, 46.8),
        [44] = (38.8, 41.4, 43.4, 46.7),
        [45] = (38.3, 41.9, 44.7, 50.7),
        [46] = (37.1, 45.6, 55.9, 73.2),
        [47] = (40.5, 55.5, 46.4, 87.4),
        [48] = (39.1, 43.3, 69.2, 80.3),
        [49] = (51.2, 56.2, 23.1, 32.8),
        [50] = (49.0, 54.9, 14.1, 24.2),
        [51] = (47.7, 49.7, 16.8, 22.6),
        [52] = (45.4, 46.9, 13.3, 16.6),
        [53] = (42.2, 46.2, 18.8, 23.0),
        [54] = (32.3, 42.2, -17.3, -6.1),
        [55] = (42.42, 42.66, 1.41, 1.79),
        [56] = (59.7, 70.1, 20.5, 31.6),
        [57] = (55.3, 69.1, 10.9, 24.2),
        [58] = (54.5, 57.8, 8.0, 15.2),
        [59] = (50.7, 53.6, 3.3, 7.3),
        [60] = (49.4, 51.6, 2.5, 6.5),
    };

    private static readonly HashSet<string>[] SamePlaceAliases =
    [
        ["Хаа Алиф", "Хаа-Алиф"],
        ["Дубай Марина", "Дубай-Марина"],
        ["Ллорет-де-Мар", "Льорет-де-Мар", "Льорет"],
        ["Диани", "Диани-Бич"],
        ["Маафуши", "Маафуши-остров"],
        ["Ньяли", "Момбаса-Ньяли"],
        ["Токмок", "Токмак"],
        ["Сахл", "Хашиш"],
        ["Святой-Влас", "Свети-Влас"],
        ["Сантьяго-де-Куба", "Сантьяго"],
        ["Пинар", "Пинар-дель-Рио"],
    ];

    private static void Near(string name, double latitude, double longitude, double tolerance = 0.35)
    {
        var resort = Geography.Resorts.Should().ContainSingle(r => r.Name == name).Subject;
        resort.Latitude.Should().BeApproximately(latitude, tolerance);
        resort.Longitude.Should().BeApproximately(longitude, tolerance);
    }

    [Fact]
    public void Tk80_ServiceSourcesDoNotCallLiveTourvisor()
    {
        var dir = Path.Combine(RepoRoot(), "src", "Services", "TourvisorFake", "TravelAgency.TourvisorFake.API");
        foreach (var file in Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                || file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
                continue;
            File.ReadAllText(file).Should().NotContain("api.tourvisor.ru");
        }
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "TravelAgency.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new InvalidOperationException("Корень репозитория не найден.");
    }
}
