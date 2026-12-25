using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using TravelAgency.Media.Application.Interfaces;
using TravelAgency.Media.Application.Services;
using TravelAgency.Media.Application.Settings;
using TravelAgency.Media.Domain;
using TravelAgency.Media.Domain.Entities;
using TravelAgency.Media.Infrastructure.Persistence;
using TravelAgency.Media.Infrastructure.Repositories;

namespace TravelAgency.Media.UnitTests.Application.Services;

public class UnsentChatAttachmentCleanupRepositoryTests
{
    private static readonly DateTimeOffset UploadedAt = new(2026, 3, 1, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task RetryUnpurged_ReloadsTrackedRowsWithThumbnails()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<MediaDbContext>().UseSqlite(connection).Options;
        await using var db = new MediaDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var first = DeletedChatFile("owner/left.jpg", "owner/left.jpg-preview-feed");
        var second = DeletedChatFile("owner/right.jpg", "owner/right.jpg-preview-feed");
        db.MediaFiles.AddRange(first, second);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var repository = new MediaFileRepository(db);
        var listed = await repository.ListDeletedUnpurgedChatAttachmentsAsync(32);
        listed.Should().HaveCount(2);
        db.ChangeTracker.Entries<MediaFile>().Should().HaveCount(2);
        db.ChangeTracker.Entries<MediaFileThumbnail>().Should().HaveCount(2);

        var storage = Substitute.For<IStorageService>();
        var chat = Substitute.For<IChatAttachmentLookup>();
        chat.ListReferencedAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new HashSet<Guid>());
        var cleanup = new UnsentChatAttachmentCleanup(
            repository,
            storage,
            chat,
            new FixedClock(UploadedAt.AddHours(24)),
            Options.Create(new UnsentChatAttachmentCleanupSettings()),
            NullLogger<UnsentChatAttachmentCleanup>.Instance);

        await cleanup.CleanupExpiredAsync(CancellationToken.None);

        await storage.Received(1).DeleteAsync("owner/left.jpg", Arg.Any<CancellationToken>());
        await storage.Received(1).DeleteAsync("owner/left.jpg-preview-feed", Arg.Any<CancellationToken>());
        await storage.Received(1).DeleteAsync("owner/right.jpg", Arg.Any<CancellationToken>());
        await storage.Received(1).DeleteAsync("owner/right.jpg-preview-feed", Arg.Any<CancellationToken>());

        await using var verify = new MediaDbContext(options);
        (await verify.MediaFiles.SingleAsync(file => file.Id == first.Id)).StorageKey
            .Should().Be($"purged/{first.Id:N}");
        (await verify.MediaFiles.SingleAsync(file => file.Id == second.Id)).StorageKey
            .Should().Be($"purged/{second.Id:N}");
    }

    private static MediaFile DeletedChatFile(string storageKey, string thumbnailKey)
    {
        var file = MediaFile.Create(
            "a.jpg",
            "image/jpeg",
            10,
            storageKey,
            "owner",
            MediaPurposes.ChatAttachment,
            uploadedAt: UploadedAt,
            chatClientId: Guid.NewGuid(),
            scanStatus: ScanStatuses.Clean);
        file.AddThumbnail(thumbnailKey, 200, 100, MediaPurposes.ChatPreviewSize);
        file.MarkAsDeleted();
        return file;
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
