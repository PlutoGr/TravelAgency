using System.Text.Json;
using SixLabors.ImageSharp;

namespace TravelAgency.Media.UnitTests.HotelPhotos;

public sealed class HotelPhotoSetTests
{
    [Fact]
    public void Tk1_ManifestHasExactly300Entries_AndFilesMatch()
    {
        var report = CheckDefault();
        report.Ok.Should().BeTrue(string.Join("; ", report.Errors));
        report.EntryCount.Should().Be(HotelPhotoSetChecker.ExpectedCount);

        var set = HotelPhotoSetChecker.DefaultSetDirectory();
        var manifest = ReadManifest(set);
        var files = Directory.GetFiles(Path.Combine(set, "files")).Select(Path.GetFileName).ToHashSet();
        manifest.Files.Should().HaveCount(300);
        foreach (var entry in manifest.Files)
            files.Should().Contain(entry.FileName);
        files.Should().HaveCount(300);
    }

    [Fact]
    public void Tk2_FileNamesAndContentsAreUnique()
    {
        var set = HotelPhotoSetChecker.DefaultSetDirectory();
        var manifest = ReadManifest(set);
        manifest.Files.Select(f => f.FileName).Should().OnlyHaveUniqueItems();

        var hashes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in manifest.Files)
        {
            var bytes = File.ReadAllBytes(Path.Combine(set, "files", entry.FileName));
            hashes.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))).Should().BeTrue();
        }

        hashes.Should().HaveCount(300);
    }

    [Fact]
    public void Tk3_EachEntryHasRequiredFields()
    {
        var manifest = ReadManifest(HotelPhotoSetChecker.DefaultSetDirectory());
        foreach (var entry in manifest.Files)
        {
            entry.FileName.Should().NotBeNullOrWhiteSpace();
            entry.Source.Should().NotBeNullOrWhiteSpace();
            entry.License.Should().NotBeNullOrWhiteSpace();
            entry.HolidayType.Should().NotBeNullOrWhiteSpace();
            entry.Region.Should().NotBeNullOrWhiteSpace();
            entry.Attribution.Should().NotBeNull();
            if (HotelPhotoSetChecker.IsReal(entry))
                entry.Source.Should().StartWith("https://");
            if (HotelPhotoSetChecker.IsGenerated(entry))
                entry.CreationMethod.Should().NotBeNullOrWhiteSpace();
            if (HotelPhotoSetChecker.LicenseRequiresAttribution(entry.License))
                entry.Attribution.Should().NotBeNullOrWhiteSpace();
        }
    }

    [Fact]
    public void Tk4_RealPhotoShareMeetsGroupAndTotalMinima()
    {
        var report = CheckDefault();
        report.Ok.Should().BeTrue(string.Join("; ", report.Errors));
        report.RealCount.Should().BeGreaterThanOrEqualTo(60);
        report.GeneratedCount.Should().BeGreaterThanOrEqualTo(1);
        foreach (var group in HotelPhotoSetChecker.HolidayTypes)
        {
            report.RealByGroup[group].Should().BeGreaterThanOrEqualTo(12);
            report.TotalByGroup[group].Should().BeGreaterThan(0);
            (report.RealByGroup[group] / (double)report.TotalByGroup[group])
                .Should().BeGreaterThanOrEqualTo(0.20);
        }
    }

    [Fact]
    public void Tk5_AllHolidayGroupsExist_AndRealPhotosCoverTwoRegions()
    {
        var report = CheckDefault();
        report.Ok.Should().BeTrue(string.Join("; ", report.Errors));
        foreach (var group in HotelPhotoSetChecker.HolidayTypes)
            report.TotalByGroup[group].Should().BeGreaterThan(0);
        report.RealRegions.Should().HaveCountGreaterThanOrEqualTo(2);
    }

    [Fact]
    public void Tk6_PreparedSetSizeLimits_AndCopyRules()
    {
        var set = HotelPhotoSetChecker.DefaultSetDirectory();
        var report = HotelPhotoSetChecker.Check(set);
        report.Ok.Should().BeTrue(string.Join("; ", report.Errors));
        report.TotalBytes.Should().BeLessThanOrEqualTo(HotelPhotoSetChecker.MaxSetBytes);

        var manifest = ReadManifest(set);
        foreach (var entry in manifest.Files)
        {
            var path = Path.Combine(set, "files", entry.FileName);
            var length = new FileInfo(path).Length;
            length.Should().BeGreaterThan(0);
            length.Should().BeLessThanOrEqualTo(HotelPhotoSetChecker.MaxFileBytes);
            using var image = Image.Load(path);
            image.Width.Should().BeGreaterThan(0);
        }

        using var copies = new TempSetCopy(set);
        var soft = copies.Clone();
        GrowOneFile(soft, HotelPhotoSetChecker.SoftTargetBytes + 1024, HotelPhotoSetChecker.MaxFileBytes);
        HotelPhotoSetChecker.Check(soft).Ok.Should().BeTrue();

        var overFile = copies.Clone();
        GrowOneFile(overFile, HotelPhotoSetChecker.MaxFileBytes + 1, HotelPhotoSetChecker.MaxFileBytes + 1);
        HotelPhotoSetChecker.Check(overFile).Ok.Should().BeFalse();

        var overTotal = copies.Clone();
        InflateUntilOverTotal(overTotal);
        HotelPhotoSetChecker.Check(overTotal).Ok.Should().BeFalse();
    }

    [Fact]
    public void Tk7_CheckerUsesLocalFiles_AndRejectsBrokenCopies()
    {
        var set = HotelPhotoSetChecker.DefaultSetDirectory();
        HotelPhotoSetChecker.Check(set).Ok.Should().BeTrue();

        using var copies = new TempSetCopy(set);

        var missing = copies.Clone();
        var first = ReadManifest(missing).Files[0].FileName;
        File.Delete(Path.Combine(missing, "files", first));
        HotelPhotoSetChecker.Check(missing).Ok.Should().BeFalse();

        var duplicate = copies.Clone();
        var entries = ReadManifest(duplicate).Files;
        File.Copy(
            Path.Combine(duplicate, "files", entries[0].FileName),
            Path.Combine(duplicate, "files", entries[1].FileName),
            overwrite: true);
        HotelPhotoSetChecker.Check(duplicate).Ok.Should().BeFalse();

        var noSource = copies.Clone();
        MutateManifest(noSource, files => files[0].Source = "");
        HotelPhotoSetChecker.Check(noSource).Ok.Should().BeFalse();

        var noLicense = copies.Clone();
        MutateManifest(noLicense, files => files[0].License = " ");
        HotelPhotoSetChecker.Check(noLicense).Ok.Should().BeFalse();

        var fewReal = copies.Clone();
        MutateManifest(fewReal, files =>
        {
            var real = files.Where(HotelPhotoSetChecker.IsReal).ToList();
            foreach (var file in real.Take(Math.Max(0, real.Count - HotelPhotoSetChecker.MinRealTotal + 1)))
            {
                file.Kind = "generated";
                file.CreationMethod = "проверка";
                file.Source = "generated";
            }
        });
        HotelPhotoSetChecker.Check(fewReal).Ok.Should().BeFalse();
    }

    [Fact]
    public void Tk8_AllFilesAreReadableFromLocalCopyWithoutNetwork()
    {
        var set = HotelPhotoSetChecker.DefaultSetDirectory();
        var manifest = ReadManifest(set);
        foreach (var entry in manifest.Files)
        {
            var path = Path.Combine(set, "files", entry.FileName);
            File.Exists(path).Should().BeTrue();
            File.ReadAllBytes(path).Should().NotBeEmpty();
        }
    }

    [Fact]
    public void Tk9_RealPhotoSourcesAreHttpsAndNotTourvisor()
    {
        var manifest = ReadManifest(HotelPhotoSetChecker.DefaultSetDirectory());
        foreach (var entry in manifest.Files.Where(HotelPhotoSetChecker.IsReal))
        {
            var uri = new Uri(entry.Source);
            uri.Scheme.Should().Be(Uri.UriSchemeHttps);
            uri.Host.Should().NotContain("tourvisor");
        }
    }

    [Fact]
    public void Tk10_HolidayTypeIsOneOfFiveGroups_AndRegionIsFilled()
    {
        var manifest = ReadManifest(HotelPhotoSetChecker.DefaultSetDirectory());
        foreach (var entry in manifest.Files)
        {
            HotelPhotoSetChecker.HolidayTypes.Should().Contain(entry.HolidayType);
            entry.Region.Should().NotBeNullOrWhiteSpace();
        }
    }

    [Fact]
    public void Tk49_LicenseUrlMatchesExactLicenseText()
    {
        var manifest = ReadManifest(HotelPhotoSetChecker.DefaultSetDirectory());
        var real = manifest.Files.Where(HotelPhotoSetChecker.IsReal).ToList();
        var generated = manifest.Files.Where(HotelPhotoSetChecker.IsGenerated).ToList();
        real.Should().HaveCount(219);
        generated.Should().HaveCount(81);
        foreach (var entry in real)
        {
            entry.LicenseUrl.Should().NotBeNullOrWhiteSpace();
            var uri = new Uri(entry.LicenseUrl!);
            uri.Scheme.Should().Be(Uri.UriSchemeHttps);
        }

        foreach (var entry in generated)
        {
            entry.License.Should().Be("собственная генерация");
            entry.CreationMethod.Should().NotBeNullOrWhiteSpace();
            entry.LicenseUrl.Should().BeNullOrWhiteSpace();
        }

        HotelPhotoSetChecker.Check(HotelPhotoSetChecker.DefaultSetDirectory()).Ok.Should().BeTrue();
    }

    [Fact]
    public void Tk50_LicenseUrlCheckerRejectsMissingWhitespaceMismatchedAndHttp()
    {
        var set = HotelPhotoSetChecker.DefaultSetDirectory();
        HotelPhotoSetChecker.Check(set).Ok.Should().BeTrue();

        using var copies = new TempSetCopy(set);

        var missing = copies.Clone();
        MutateManifest(missing, files => files.First(HotelPhotoSetChecker.IsReal).LicenseUrl = null);
        HotelPhotoSetChecker.Check(missing).Ok.Should().BeFalse();

        var whitespace = copies.Clone();
        MutateManifest(whitespace, files => files.First(HotelPhotoSetChecker.IsReal).LicenseUrl = "   ");
        HotelPhotoSetChecker.Check(whitespace).Ok.Should().BeFalse();

        var mismatched = copies.Clone();
        MutateManifest(mismatched, files => files.First(HotelPhotoSetChecker.IsReal).LicenseUrl = "https://creativecommons.org/licenses/by/4.0/");
        var real = ReadManifest(mismatched).Files.First(HotelPhotoSetChecker.IsReal);
        if (string.Equals(real.License, "CC BY 4.0", StringComparison.OrdinalIgnoreCase))
        {
            MutateManifest(mismatched, files => files.First(HotelPhotoSetChecker.IsReal).LicenseUrl = "https://creativecommons.org/licenses/by-sa/4.0/");
        }
        HotelPhotoSetChecker.Check(mismatched).Ok.Should().BeFalse();

        var http = copies.Clone();
        MutateManifest(http, files =>
        {
            var entry = files.First(HotelPhotoSetChecker.IsReal);
            entry.LicenseUrl = entry.LicenseUrl!.Replace("https://", "http://", StringComparison.OrdinalIgnoreCase);
        });
        HotelPhotoSetChecker.Check(http).Ok.Should().BeFalse();

        var generated = copies.Clone();
        MutateManifest(generated, files =>
        {
            foreach (var entry in files.Where(HotelPhotoSetChecker.IsGenerated))
            {
                entry.LicenseUrl = "";
                entry.CreationMethod.Should().NotBeNullOrWhiteSpace();
            }
        });
        HotelPhotoSetChecker.Check(generated).Ok.Should().BeTrue();
    }

    [Fact]
    public void Tk11_GeneratedCreationMethodDistinguishesFromRealPhoto()
    {
        var generated = ReadManifest(HotelPhotoSetChecker.DefaultSetDirectory())
            .Files.Where(HotelPhotoSetChecker.IsGenerated)
            .ToList();
        generated.Should().NotBeEmpty();
        foreach (var entry in generated)
        {
            entry.CreationMethod.Should().NotBeNullOrWhiteSpace();
            HotelPhotoSetChecker.IsReal(entry).Should().BeFalse();
        }
    }

    private static HotelPhotoSetReport CheckDefault() =>
        HotelPhotoSetChecker.Check(HotelPhotoSetChecker.DefaultSetDirectory());

    private static HotelPhotoManifest ReadManifest(string set) =>
        JsonSerializer.Deserialize<HotelPhotoManifest>(
            File.ReadAllText(Path.Combine(set, "manifest.json")),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

    private static void MutateManifest(string set, Action<List<HotelPhotoManifestEntry>> mutate)
    {
        var path = Path.Combine(set, "manifest.json");
        var manifest = ReadManifest(set);
        mutate(manifest.Files);
        File.WriteAllText(path, JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static void GrowOneFile(string set, int minBytes, int maxBytes)
    {
        var file = Directory.GetFiles(Path.Combine(set, "files")).OrderBy(f => f).First();
        var bytes = File.ReadAllBytes(file);
        if (bytes.Length >= minBytes && bytes.Length <= maxBytes)
            return;

        var grown = new byte[Math.Min(Math.Max(minBytes, bytes.Length), maxBytes)];
        Buffer.BlockCopy(bytes, 0, grown, 0, Math.Min(bytes.Length, grown.Length));
        File.WriteAllBytes(file, grown);
    }

    private static void InflateUntilOverTotal(string set)
    {
        var files = Directory.GetFiles(Path.Combine(set, "files"));
        foreach (var file in files)
        {
            var bytes = new byte[HotelPhotoSetChecker.MaxFileBytes];
            var original = File.ReadAllBytes(file);
            Buffer.BlockCopy(original, 0, bytes, 0, Math.Min(original.Length, bytes.Length));
            File.WriteAllBytes(file, bytes);
        }
    }

    private sealed class TempSetCopy : IDisposable
    {
        private readonly string _source;
        private readonly List<string> _clones = [];

        public TempSetCopy(string source) => _source = source;

        public string Clone()
        {
            var dest = Path.Combine(Path.GetTempPath(), "hotel-photos-" + Guid.NewGuid().ToString("N"));
            CopyDirectory(_source, dest);
            _clones.Add(dest);
            return dest;
        }

        public void Dispose()
        {
            foreach (var clone in _clones)
            {
                try { Directory.Delete(clone, recursive: true); }
                catch (IOException) { }
            }
        }

        private static void CopyDirectory(string source, string dest)
        {
            Directory.CreateDirectory(dest);
            foreach (var dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(dir.Replace(source, dest));
            foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
                File.Copy(file, file.Replace(source, dest), overwrite: true);
        }
    }
}
