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
