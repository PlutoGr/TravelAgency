using TravelAgency.Media.Application.Features.Files;
using TravelAgency.Media.Application.Interfaces;
using TravelAgency.Media.Domain;
using TravelAgency.Media.Domain.Entities;
using TravelAgency.Media.Domain.Interfaces;
using TravelAgency.Shared.Contracts.Authorization;
using TravelAgency.Shared.Contracts.Media;

namespace TravelAgency.Media.UnitTests.Application.Features;

public class GetMediaScanStatusQueryHandlerTests
{
    private static readonly Guid OwnerId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid OtherId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

    [Fact]
    public async Task Handle_DeletedVisibleChatFile_ReturnsUnavailable()
    {
        var file = ChatFile(OwnerId, ScanStatuses.Clean);
        file.MarkAsDeleted();
        var handler = Handler(file);

        var result = await handler.Handle(
            new GetMediaScanStatusQuery([file.Id], OwnerId, [AppRoles.Client]),
            CancellationToken.None);

        result.Files.Should().ContainSingle();
        result.Files[0].Id.Should().Be(file.Id);
        result.Files[0].ScanStatus.Should().Be(MediaScanStatuses.Unavailable);
    }

    [Fact]
    public async Task Handle_UnknownAndForeignIds_AreOmitted()
    {
        var own = ChatFile(OwnerId, ScanStatuses.Pending);
        var foreign = ChatFile(OtherId, ScanStatuses.Clean);
        var unknown = Guid.NewGuid();
        var handler = Handler(own, foreign);

        var result = await handler.Handle(
            new GetMediaScanStatusQuery([own.Id, foreign.Id, unknown], OwnerId, [AppRoles.Client]),
            CancellationToken.None);

        result.Files.Should().ContainSingle();
        result.Files[0].Id.Should().Be(own.Id);
        result.Files[0].ScanStatus.Should().Be(ScanStatuses.Pending);
    }

    [Fact]
    public async Task Handle_PendingCleanBlocked_KeepLiveStatus()
    {
        var pending = ChatFile(OwnerId, ScanStatuses.Pending);
        var clean = ChatFile(OwnerId, ScanStatuses.Clean);
        var blocked = ChatFile(OwnerId, ScanStatuses.Blocked);
        var handler = Handler(pending, clean, blocked);

        var result = await handler.Handle(
            new GetMediaScanStatusQuery([pending.Id, clean.Id, blocked.Id], OwnerId, [AppRoles.Client]),
            CancellationToken.None);

        result.Files.Select(item => item.ScanStatus).Should().Equal(
            ScanStatuses.Pending,
            ScanStatuses.Clean,
            ScanStatuses.Blocked);
    }

    private static GetMediaScanStatusQueryHandler Handler(params MediaFile[] files)
    {
        var repository = Substitute.For<IMediaFileRepository>();
        repository.GetByIdsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var ids = call.Arg<IReadOnlyCollection<Guid>>();
                return Task.FromResult<IReadOnlyList<MediaFile>>(files.Where(file => ids.Contains(file.Id)).ToList());
            });
        var access = Substitute.For<IChatAccessLookup>();
        access.CanAccessAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(true);
        return new GetMediaScanStatusQueryHandler(repository, access);
    }

    private static MediaFile ChatFile(Guid ownerId, string scanStatus) =>
        MediaFile.Create(
            "file.pdf",
            "application/pdf",
            16,
            "owner/file.pdf",
            ownerId.ToString(),
            MediaPurposes.ChatAttachment,
            chatClientId: ownerId,
            scanStatus: scanStatus);
}
