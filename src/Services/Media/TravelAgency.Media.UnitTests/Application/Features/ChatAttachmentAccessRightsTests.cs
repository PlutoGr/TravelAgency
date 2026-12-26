using TravelAgency.Media.Application.Exceptions;
using TravelAgency.Media.Application.Features.Files;
using TravelAgency.Media.Application.Features.Get;
using TravelAgency.Media.Application.Features.Upload;
using TravelAgency.Media.Application.Interfaces;
using TravelAgency.Media.Domain;
using TravelAgency.Media.Domain.Entities;
using TravelAgency.Media.Domain.Enums;
using TravelAgency.Media.Domain.Exceptions;
using TravelAgency.Media.Domain.Interfaces;
using TravelAgency.Shared.Contracts.Abstractions;
using TravelAgency.Shared.Contracts.Authorization;
using Microsoft.Extensions.Options;
using TravelAgency.Media.Application.Settings;

namespace TravelAgency.Media.UnitTests.Application.Features;

public class ChatAttachmentAccessRightsTests
{
    private static readonly Guid OwnerId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid ChatClientId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid ManagerA = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private static readonly Guid ManagerB = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
    private static readonly Guid AdminId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");

    [Fact]
    public async Task Tk16_ManagerWithoutRight_ForeignChatFileAndPreviewAndStatus_AreRefused()
    {
        var file = CleanChatFile(OwnerId, ChatClientId);
        var access = DeniedAccess();
        var storage = Storage();
        var repository = Repository(file);

        var get = new GetMediaQueryHandler(repository, storage, access);
        var preview = new GetChatAttachmentPreviewQueryHandler(repository, storage, access);
        var status = new GetMediaScanStatusQueryHandler(repository, access);

        var download = async () => await get.Handle(
            new GetMediaQuery(file.Id, ManagerA, [AppRoles.Manager], []),
            CancellationToken.None);
        await download.Should().ThrowAsync<MediaNotFoundException>();

        var thumb = async () => await preview.Handle(
            new GetChatAttachmentPreviewQuery(file.Id, ManagerA, [AppRoles.Manager], Rights: []),
            CancellationToken.None);
        await thumb.Should().ThrowAsync<MediaNotFoundException>();

        var listed = await status.Handle(
            new GetMediaScanStatusQuery([file.Id], ManagerA, [AppRoles.Manager], []),
            CancellationToken.None);
        listed.Files.Should().BeEmpty();
        await storage.DidNotReceive().DownloadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Tk17_ManagerWithoutRight_UploadIntoForeignChat_IsForbidden()
    {
        var access = DeniedAccess();
        var current = Substitute.For<ICurrentUserService>();
        current.UserId.Returns(ManagerA);
        current.Role.Returns(AppRoles.Manager);
        current.IsAuthenticated.Returns(true);
        current.Rights.Returns([]);
        var accounts = Substitute.For<IUserAccountLookup>();
        accounts.FindAsync(ChatClientId, Arg.Any<CancellationToken>())
            .Returns(new UserAccount(ChatClientId, AppRoles.Client));
        var repository = Substitute.For<IMediaFileRepository>();
        var handler = new UploadMediaCommandHandler(
            Substitute.For<IStorageService>(),
            Substitute.For<IImageProcessingService>(),
            repository,
            current,
            Options.Create(new UploadSettings { ChatAttachmentUploadsPerHour = 120 }),
            TimeProvider.System,
            accounts,
            access);

        var act = async () => await handler.Handle(
            new UploadMediaCommand(
                new MemoryStream([0x25, 0x50, 0x44, 0x46]),
                "a.pdf",
                "application/pdf",
                4,
                MediaPurposes.ChatAttachment,
                ChatClientId,
                false),
            CancellationToken.None);

        await act.Should().ThrowAsync<MediaAccessDeniedException>();
        await repository.DidNotReceive().TryReserveChatUploadAsync(
            Arg.Any<MediaFile>(),
            Arg.Any<int>(),
            Arg.Any<DateTimeOffset>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Tk18_OwnFreeOthersAndAdminAndClient_KeepChatFileAccess()
    {
        var file = CleanChatFile(OwnerId, ChatClientId);
        file.AddThumbnail("feed-key", 200, 200, MediaPurposes.ChatPreviewSize);
        var access = AllowedAccess();
        var storage = Storage();
        var repository = Repository(file);
        var get = new GetMediaQueryHandler(repository, storage, access);

        (await get.Handle(new GetMediaQuery(file.Id, ManagerA, [AppRoles.Manager], []), CancellationToken.None))
            .Content.Should().NotBeNull();
        (await get.Handle(new GetMediaQuery(file.Id, ManagerB, [AppRoles.Manager], [ManagerRights.OthersClients]), CancellationToken.None))
            .Content.Should().NotBeNull();
        (await get.Handle(new GetMediaQuery(file.Id, AdminId, [AppRoles.Admin], ManagerRights.All), CancellationToken.None))
            .Content.Should().NotBeNull();
        (await get.Handle(new GetMediaQuery(file.Id, ChatClientId, [AppRoles.Client], []), CancellationToken.None))
            .Content.Should().NotBeNull();
        (await get.Handle(new GetMediaQuery(file.Id, OwnerId, [AppRoles.Manager], []), CancellationToken.None))
            .Content.Should().NotBeNull();
    }

    private static IChatAccessLookup DeniedAccess()
    {
        var access = Substitute.For<IChatAccessLookup>();
        access.CanAccessAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(false);
        return access;
    }

    private static IChatAccessLookup AllowedAccess()
    {
        var access = Substitute.For<IChatAccessLookup>();
        access.CanAccessAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(true);
        return access;
    }

    private static IStorageService Storage()
    {
        var storage = Substitute.For<IStorageService>();
        storage.DownloadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<Stream>(new MemoryStream([1, 2, 3])));
        return storage;
    }

    private static IMediaFileRepository Repository(MediaFile file)
    {
        var repository = Substitute.For<IMediaFileRepository>();
        repository.GetByIdAsync(file.Id, Arg.Any<CancellationToken>()).Returns(file);
        repository.GetByIdsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns([file]);
        return repository;
    }

    private static MediaFile CleanChatFile(Guid ownerId, Guid chatClientId) =>
        MediaFile.Create(
            "file.pdf",
            "application/pdf",
            16,
            "owner/file.pdf",
            ownerId.ToString(),
            MediaPurposes.ChatAttachment,
            chatClientId: chatClientId,
            scanStatus: ScanStatuses.Clean);
}
