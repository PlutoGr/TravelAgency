using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.Exceptions;
using TravelAgency.Chat.Application.Features.Messages.Queries.GetMessages;
using TravelAgency.Chat.Domain.Entities;
using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Shared.Contracts.Abstractions;

namespace TravelAgency.Chat.UnitTests.Application.Queries;

public class GetMessagesQueryHandlerTests
{
    private readonly IBookingGrpcClient _bookingGrpcClient = Substitute.For<IBookingGrpcClient>();
    private readonly ICurrentUserService _currentUserService = Substitute.For<ICurrentUserService>();
    private readonly IChatMessageRepository _messageRepository = Substitute.For<IChatMessageRepository>();
    private readonly GetMessagesQueryHandler _handler;

    private static readonly Guid BookingId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();

    public GetMessagesQueryHandlerTests()
    {
        _handler = new GetMessagesQueryHandler(_bookingGrpcClient, _currentUserService, _messageRepository);
    }

    [Fact]
    public async Task Handle_WhenUserHasAccess_ReturnsMessages()
    {
        _bookingGrpcClient
            .ValidateBookingAccessAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(true);
        _currentUserService.UserId.Returns(UserId);

        var message = ChatMessage.Create(
            Guid.NewGuid(),
            1,
            Guid.NewGuid().ToString(),
            "Test User",
            SenderRole.Client,
            "Hello",
            new FixedClock(new DateTimeOffset(2026, 6, 1, 8, 0, 0, TimeSpan.Zero)),
            BookingId);

        _messageRepository
            .GetByBookingIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new[] { message }.ToList().AsReadOnly());

        var result = await _handler.Handle(new GetMessagesQuery(BookingId), CancellationToken.None);

        result.Should().NotBeNull().And.HaveCount(1);
        result[0].BookingId.Should().Be(BookingId);
        result[0].Text.Should().Be("Hello");
        result[0].SenderRole.Should().Be(nameof(SenderRole.Client));
    }

    [Fact]
    public async Task Handle_WhenUserHasNoAccess_ThrowsForbiddenException()
    {
        _bookingGrpcClient
            .ValidateBookingAccessAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(false);
        _currentUserService.UserId.Returns(UserId);

        var act = async () => await _handler.Handle(new GetMessagesQuery(BookingId), CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>()
            .WithMessage("*access*");
    }

    [Fact]
    public async Task Handle_WhenNoMessages_ReturnsEmptyList()
    {
        _bookingGrpcClient
            .ValidateBookingAccessAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(true);
        _currentUserService.UserId.Returns(UserId);

        _messageRepository
            .GetByBookingIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<ChatMessage>().ToList().AsReadOnly());

        var result = await _handler.Handle(new GetMessagesQuery(BookingId), CancellationToken.None);

        result.Should().NotBeNull().And.BeEmpty();
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
