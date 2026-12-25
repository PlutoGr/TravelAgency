using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TravelAgency.Media.Domain;
using TravelAgency.Media.Domain.Entities;
using TravelAgency.Media.Domain.Enums;
using TravelAgency.Media.Infrastructure.Persistence;
using TravelAgency.Media.Infrastructure.Repositories;

namespace TravelAgency.Media.UnitTests.Infrastructure;

public class MediaFileRepositoryTests
{
    [Fact]
    public async Task MarkPublic_PublishesOnlyActiveTourImages()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<MediaDbContext>().UseSqlite(connection).Options;
        await using var db = new MediaDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var tourImage = File("cover.jpg", MediaPurposes.TourImage);
        var general = File("note.jpg", MediaPurposes.General);
        var deleted = File("gone.jpg", MediaPurposes.TourImage);
        deleted.MarkPublic();
        deleted.MarkAsDeleted();
        var alreadyPublic = File("old.jpg", MediaPurposes.TourImage);
        alreadyPublic.MarkPublic();

        db.MediaFiles.AddRange(tourImage, general, deleted, alreadyPublic);
        await db.SaveChangesAsync();

        var repository = new MediaFileRepository(db);
        await repository.MarkPublicAsync(
            [tourImage.Id, general.Id, deleted.Id, alreadyPublic.Id, Guid.NewGuid()]);

        await using var verify = new MediaDbContext(options);
        (await verify.MediaFiles.SingleAsync(file => file.Id == tourImage.Id)).IsPublic.Should().BeTrue();
        (await verify.MediaFiles.SingleAsync(file => file.Id == general.Id)).IsPublic.Should().BeFalse();
        var deletedRow = await verify.MediaFiles.SingleAsync(file => file.Id == deleted.Id);
        deletedRow.IsPublic.Should().BeTrue();
        deletedRow.Status.Should().Be(MediaFileStatus.Deleted);
        (await verify.MediaFiles.SingleAsync(file => file.Id == alreadyPublic.Id)).IsPublic.Should().BeTrue();
    }

    [Fact]
    public async Task ScanUpdates_SkipDeletedRows()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<MediaDbContext>().UseSqlite(connection).Options;
        await using var db = new MediaDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var deleted = PendingChatFile();
        deleted.MarkAsDeleted();
        db.MediaFiles.Add(deleted);
        await db.SaveChangesAsync();

        var repository = new MediaFileRepository(db);
        var attemptedAt = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
        (await repository.TryMarkScanCleanAsync(
            deleted,
            "clean/deleted",
            [("preview", 10, 10, MediaPurposes.ChatPreviewSize)])).Should().BeFalse();
        (await repository.TryMarkScanBlockedAsync(deleted.Id)).Should().BeFalse();
        await repository.DeferScanAsync(deleted.Id, attemptedAt);

        await using var verify = new MediaDbContext(options);
        var row = await verify.MediaFiles.Include(file => file.Thumbnails).SingleAsync();
        row.Status.Should().Be(MediaFileStatus.Deleted);
        row.ScanStatus.Should().Be(ScanStatuses.Pending);
        row.LastScanAttemptAt.Should().BeNull();
        row.Thumbnails.Should().BeEmpty();
        row.StorageKey.Should().StartWith("quarantine/");
    }

    [Fact]
    public async Task TryMarkScanClean_WritesThumbnailInTheSameSave()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<MediaDbContext>().UseSqlite(connection).Options;
        await using var db = new MediaDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var file = PendingChatFile();
        file.NoteNotAnImage();
        db.MediaFiles.Add(file);
        await db.SaveChangesAsync();

        var repository = new MediaFileRepository(db);
        var marked = await repository.TryMarkScanCleanAsync(
            file,
            "files/clean",
            [
                ("files/clean-preview-feed", 20, 10, MediaPurposes.ChatPreviewSize),
                ("files/clean-preview-feed-lg", 80, 40, MediaPurposes.ChatPreviewLargeSize)
            ]);

        marked.Should().BeTrue();
        await using var verify = new MediaDbContext(options);
        var row = await verify.MediaFiles.Include(item => item.Thumbnails).SingleAsync();
        row.ScanStatus.Should().Be(ScanStatuses.Clean);
        row.StorageKey.Should().Be("files/clean");
        row.Thumbnails.Should().Contain(thumb => thumb.StorageKey == "files/clean-preview-feed");
        row.Thumbnails.Should().Contain(thumb => thumb.StorageKey == "files/clean-preview-feed-lg");
    }

    private static MediaFile PendingChatFile() =>
        MediaFile.Create(
            "a.jpg",
            "image/jpeg",
            10,
            "quarantine/a.jpg",
            "owner",
            MediaPurposes.ChatAttachment,
            width: 8,
            height: 8,
            chatClientId: Guid.NewGuid(),
            scanStatus: ScanStatuses.Pending);

    private static MediaFile File(string name, string purpose) =>
        MediaFile.Create(name, "image/jpeg", 10, name, "owner", purpose, width: 1600, height: 900);
}
