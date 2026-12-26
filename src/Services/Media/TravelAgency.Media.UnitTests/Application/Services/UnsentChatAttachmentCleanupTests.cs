using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using TravelAgency.Media.Application.Exceptions;
using TravelAgency.Media.Application.Interfaces;
using TravelAgency.Media.Application.Services;
using TravelAgency.Media.Application.Settings;
using TravelAgency.Media.Domain;
using TravelAgency.Media.Domain.Entities;
using TravelAgency.Media.Domain.Enums;
using TravelAgency.Media.Domain.Interfaces;

namespace TravelAgency.Media.UnitTests.Application.Services;

public class UnsentChatAttachmentCleanupTests
{
    private static readonly DateTimeOffset UploadedAt = new(2026, 3, 1, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Cleanup_UsesInjectedClockAndTtl()
    {
        var file = ChatFile("quarantine/a.pdf");
        var repository = Substitute.For<IMediaFileRepository>();
        repository.ListDeletedUnpurgedChatAttachmentsAsync(32, Arg.Any<CancellationToken>())
            .Returns([]);
        repository.ListExpiredChatAttachmentsAsync(UploadedAt, 32, Arg.Any<CancellationToken>())
            .Returns([file]);
        repository.TryMarkUnattachedChatDeletedAsync(file.Id, UploadedAt, Arg.Any<CancellationToken>())
            .Returns(true);
        repository.ReloadByIdAsync(file.Id, Arg.Any<CancellationToken>()).Returns(file);
        var storage = Substitute.For<IStorageService>();
        var chat = Substitute.For<IChatAttachmentLookup>();
        chat.ListReferencedAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new HashSet<Guid>());
        var clock = new FixedClock(UploadedAt.AddHours(24));
        var cleanup = Create(repository, storage, chat, clock);

        await cleanup.CleanupExpiredAsync(CancellationToken.None);

        await repository.Received(1).ListExpiredChatAttachmentsAsync(UploadedAt, 32, Arg.Any<CancellationToken>());
        await storage.Received(1).DeleteAsync("quarantine/a.pdf", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Cleanup_ReloadsKeysAfterScanMovesTheFile()
    {
        var pending = ChatFile("quarantine/owner/a.jpg");
        var clean = MediaFile.Create(
            "a.jpg",
            "image/jpeg",
            10,
            "owner/a.jpg",
            "owner",
            MediaPurposes.ChatAttachment,
            id: pending.Id,
            uploadedAt: UploadedAt,
            chatClientId: pending.ChatClientId,
            scanStatus: ScanStatuses.Clean);
        clean.AddThumbnail("owner/a.jpg-preview-feed", 200, 100, MediaPurposes.ChatPreviewSize);
        clean.MarkAsDeleted();

        var repository = Substitute.For<IMediaFileRepository>();
        repository.ListDeletedUnpurgedChatAttachmentsAsync(32, Arg.Any<CancellationToken>())
            .Returns([]);
        repository.ListExpiredChatAttachmentsAsync(UploadedAt, 32, Arg.Any<CancellationToken>())
            .Returns([pending]);
        repository.TryMarkUnattachedChatDeletedAsync(pending.Id, UploadedAt, Arg.Any<CancellationToken>())
            .Returns(true);
        repository.ReloadByIdAsync(pending.Id, Arg.Any<CancellationToken>()).Returns(clean);
        var storage = Substitute.For<IStorageService>();
        var chat = Substitute.For<IChatAttachmentLookup>();
        chat.ListReferencedAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new HashSet<Guid>());
        var cleanup = Create(repository, storage, chat, new FixedClock(UploadedAt.AddHours(24)));

        await cleanup.CleanupExpiredAsync(CancellationToken.None);

        await storage.Received(1).DeleteAsync("quarantine/owner/a.jpg", Arg.Any<CancellationToken>());
        await storage.Received(1).DeleteAsync("owner/a.jpg", Arg.Any<CancellationToken>());
        await storage.Received(1).DeleteAsync("owner/a.jpg-preview-feed", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Cleanup_ChatUnavailable_DoesNotDelete()
    {
        var file = ChatFile("quarantine/a.pdf");
        var repository = Substitute.For<IMediaFileRepository>();
        repository.ListDeletedUnpurgedChatAttachmentsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns([]);
        repository.ListExpiredChatAttachmentsAsync(Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns([file]);
        var storage = Substitute.For<IStorageService>();
        var chat = Substitute.For<IChatAttachmentLookup>();
        chat.ListReferencedAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns<Task<IReadOnlySet<Guid>>>(_ => throw new ChatDirectoryUnavailableException("Chat is unavailable."));
        var cleanup = Create(repository, storage, chat, new FixedClock(UploadedAt.AddDays(2)));

        await cleanup.CleanupExpiredAsync(CancellationToken.None);

        await repository.DidNotReceive().TryMarkUnattachedChatDeletedAsync(
            Arg.Any<Guid>(),
            Arg.Any<DateTimeOffset>(),
            Arg.Any<CancellationToken>());
        await storage.DidNotReceive().DeleteAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RetryUnpurged_ReferencedDeletedFile_DoesNotPurge()
    {
        var file = ChatFile("owner/sent.jpg");
        file.MarkAsDeleted();
        var repository = Substitute.For<IMediaFileRepository>();
        repository.ListDeletedUnpurgedChatAttachmentsAsync(32, Arg.Any<CancellationToken>())
            .Returns([file]);
        repository.ListExpiredChatAttachmentsAsync(Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns([]);
        repository.ReloadByIdAsync(file.Id, Arg.Any<CancellationToken>()).Returns(file);
        var storage = Substitute.For<IStorageService>();
        var chat = Substitute.For<IChatAttachmentLookup>();
        chat.ListReferencedAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var ids = call.Arg<IReadOnlyCollection<Guid>>();
                return Task.FromResult<IReadOnlySet<Guid>>(ids.Contains(file.Id) ? new HashSet<Guid> { file.Id } : []);
            });
        var cleanup = Create(repository, storage, chat, new FixedClock(UploadedAt.AddHours(24)));

        await cleanup.CleanupExpiredAsync(CancellationToken.None);

        await storage.DidNotReceive().DeleteAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await repository.DidNotReceive().ForgetDeletedChatBytesAsync(
            Arg.Any<Guid>(),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>());
        await repository.Received(1).MarkDeletedChatAttachmentsAsync(
            Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(file.Id)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RetryUnpurged_ChatUnavailable_DoesNotPurge()
    {
        var file = ChatFile("owner/hold.jpg");
        file.MarkAsDeleted();
        var repository = Substitute.For<IMediaFileRepository>();
        repository.ListDeletedUnpurgedChatAttachmentsAsync(32, Arg.Any<CancellationToken>())
            .Returns([file]);
        repository.ListExpiredChatAttachmentsAsync(Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns([]);
        var storage = Substitute.For<IStorageService>();
        var chat = Substitute.For<IChatAttachmentLookup>();
        chat.ListReferencedAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns<Task<IReadOnlySet<Guid>>>(_ => throw new ChatDirectoryUnavailableException("Chat is unavailable."));
        var cleanup = Create(repository, storage, chat, new FixedClock(UploadedAt.AddHours(24)));

        await cleanup.CleanupExpiredAsync(CancellationToken.None);

        await storage.DidNotReceive().DeleteAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await repository.DidNotReceive().ForgetDeletedChatBytesAsync(
            Arg.Any<Guid>(),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>());
    }

    private static UnsentChatAttachmentCleanup Create(
        IMediaFileRepository repository,
        IStorageService storage,
        IChatAttachmentLookup chat,
        TimeProvider clock) =>
        new(
            repository,
            storage,
            chat,
            clock,
            Options.Create(new UnsentChatAttachmentCleanupSettings()),
            NullLogger<UnsentChatAttachmentCleanup>.Instance);

    private static MediaFile ChatFile(string key) =>
        MediaFile.Create(
            "a.pdf",
            "application/pdf",
            10,
            key,
            "owner",
            MediaPurposes.ChatAttachment,
            uploadedAt: UploadedAt,
            chatClientId: Guid.NewGuid(),
            scanStatus: ScanStatuses.Pending);

    private sealed class FixedClock(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
