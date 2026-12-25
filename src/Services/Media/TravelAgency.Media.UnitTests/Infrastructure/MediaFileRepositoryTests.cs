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

    [Fact]
    public async Task BindAndCleanupDelete_KeepSentAndYoungFiles()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<MediaDbContext>().UseSqlite(connection).Options;
        await using var db = new MediaDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var uploadedAt = new DateTimeOffset(2026, 3, 1, 8, 0, 0, TimeSpan.Zero);
        var cutoff = uploadedAt.AddHours(24);
        var expired = MediaFile.Create(
            "old.pdf",
            "application/pdf",
            10,
            "quarantine/old.pdf",
            "owner",
            MediaPurposes.ChatAttachment,
            uploadedAt: uploadedAt,
            chatClientId: Guid.NewGuid(),
            scanStatus: ScanStatuses.Pending);
        var sent = MediaFile.Create(
            "sent.pdf",
            "application/pdf",
            10,
            "quarantine/sent.pdf",
            "owner",
            MediaPurposes.ChatAttachment,
            uploadedAt: uploadedAt,
            chatClientId: Guid.NewGuid(),
            scanStatus: ScanStatuses.Pending);
        db.MediaFiles.AddRange(expired, sent);
        await db.SaveChangesAsync();

        var repository = new MediaFileRepository(db);
        (await repository.BindChatAttachmentsAsync([sent.Id])).Should().Equal(sent.Id);
        (await repository.BindChatAttachmentsAsync([sent.Id, Guid.NewGuid()])).Should().BeEmpty();
        await using (var check = new MediaDbContext(options))
        {
            (await check.MediaFiles.SingleAsync(file => file.Id == expired.Id)).ChatAttached.Should().BeFalse();
        }
        (await repository.ListExpiredChatAttachmentsAsync(cutoff, 32)).Select(file => file.Id)
            .Should().Equal(expired.Id);
        (await repository.TryMarkUnattachedChatDeletedAsync(sent.Id, cutoff)).Should().BeFalse();
        (await repository.TryMarkUnattachedChatDeletedAsync(expired.Id, uploadedAt.AddHours(-1))).Should().BeFalse();
        (await repository.TryMarkUnattachedChatDeletedAsync(expired.Id, cutoff)).Should().BeTrue();
        (await repository.BindChatAttachmentsAsync([expired.Id])).Should().BeEmpty();

        await using var verify = new MediaDbContext(options);
        (await verify.MediaFiles.SingleAsync(file => file.Id == sent.Id)).Status.Should().Be(MediaFileStatus.Active);
        (await verify.MediaFiles.SingleAsync(file => file.Id == expired.Id)).Status.Should().Be(MediaFileStatus.Deleted);
    }

    [Fact]
    public async Task ReloadById_SeesScanMoveAfterTheRowWasTracked()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<MediaDbContext>().UseSqlite(connection).Options;
        await using var db = new MediaDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var uploadedAt = new DateTimeOffset(2026, 3, 1, 8, 0, 0, TimeSpan.Zero);
        var file = MediaFile.Create(
            "a.jpg",
            "image/jpeg",
            10,
            "quarantine/owner/a.jpg",
            "owner",
            MediaPurposes.ChatAttachment,
            uploadedAt: uploadedAt,
            chatClientId: Guid.NewGuid(),
            scanStatus: ScanStatuses.Pending);
        file.AddThumbnail("quarantine/owner/a.jpg-preview-feed", 80, 40, MediaPurposes.ChatPreviewSize);
        var neighbour = MediaFile.Create(
            "b.jpg",
            "image/jpeg",
            10,
            "quarantine/owner/b.jpg",
            "owner",
            MediaPurposes.ChatAttachment,
            uploadedAt: uploadedAt,
            chatClientId: Guid.NewGuid(),
            scanStatus: ScanStatuses.Pending);
        neighbour.AddThumbnail("quarantine/owner/b.jpg-preview-feed", 80, 40, MediaPurposes.ChatPreviewSize);
        db.MediaFiles.AddRange(file, neighbour);
        await db.SaveChangesAsync();

        var repository = new MediaFileRepository(db);
        var listed = await repository.ListExpiredChatAttachmentsAsync(uploadedAt.AddHours(24), 32);
        listed.Should().HaveCount(2);
        db.ChangeTracker.Entries<MediaFileThumbnail>().Should().HaveCount(2);

        await using (var scan = new MediaDbContext(options))
        {
            var row = await scan.MediaFiles.Include(item => item.Thumbnails).SingleAsync(item => item.Id == file.Id);
            row.MarkScanClean("owner/a.jpg");
            row.AddThumbnail("owner/a.jpg-preview-feed", 200, 100, MediaPurposes.ChatPreviewSize);
            await scan.SaveChangesAsync();
        }

        var stale = await repository.GetByIdAsync(file.Id);
        stale!.StorageKey.Should().Be("quarantine/owner/a.jpg");

        var fresh = await repository.ReloadByIdAsync(file.Id);
        fresh!.StorageKey.Should().Be("owner/a.jpg");
        fresh.Thumbnails.Should().Contain(thumb => thumb.StorageKey == "owner/a.jpg-preview-feed");
        db.ChangeTracker.Entries<MediaFile>().Should().Contain(entry => entry.Entity.Id == neighbour.Id);
    }

    [Fact]
    public async Task BindChatAttachments_WhenOneIdMissing_BindsNone()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<MediaDbContext>().UseSqlite(connection).Options;
        await using var db = new MediaDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var first = PendingChatFile();
        var second = PendingChatFile();
        second.MarkAsDeleted();
        db.MediaFiles.AddRange(first, second);
        await db.SaveChangesAsync();

        var repository = new MediaFileRepository(db);
        (await repository.BindChatAttachmentsAsync([first.Id, second.Id])).Should().BeEmpty();

        await using var verify = new MediaDbContext(options);
        (await verify.MediaFiles.SingleAsync(file => file.Id == first.Id)).ChatAttached.Should().BeFalse();
        (await verify.MediaFiles.SingleAsync(file => file.Id == second.Id)).ChatAttached.Should().BeFalse();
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
