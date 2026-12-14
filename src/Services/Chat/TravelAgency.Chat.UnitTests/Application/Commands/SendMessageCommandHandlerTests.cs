using Microsoft.Extensions.Logging.Abstractions;
using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.Conversations;
using TravelAgency.Chat.Application.DTOs;
using TravelAgency.Shared.Contracts.Abstractions;
using TravelAgency.Chat.Application.Exceptions;
using TravelAgency.Chat.Application.Features.Messages.Commands.SendMessage;
using TravelAgency.Chat.Domain.Entities;
using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Chat.Domain.Models;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Chat.UnitTests.Application.Commands;

public class SendMessageCommandHandlerTests
{
    private readonly IBookingGrpcClient _bookingGrpcClient = Substitute.For<IBookingGrpcClient>();
    private readonly ICurrentUserService _currentUserService = Substitute.For<ICurrentUserService>();
    private readonly IChatMessageRepository _messageRepository = Substitute.For<IChatMessageRepository>();
    private readonly IChatConversationRepository _conversations = Substitute.For<IChatConversationRepository>();
    private readonly IIdentityGrpcClient _identity = Substitute.For<IIdentityGrpcClient>();
    private readonly SendMessageCommandHandler _handler;

    private static readonly Guid BookingId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid ClientId = Guid.NewGuid();
    private const string IdentityName = "Test User";
    private const string TokenEmail = "token@example.com";
    private static readonly TimeProvider Clock = new FixedClock(new DateTimeOffset(2026, 6, 1, 8, 0, 0, TimeSpan.Zero));

    public SendMessageCommandHandlerTests()
    {
        _bookingGrpcClient
            .GetBookingClientIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(ClientId);
        _identity
            .GetUsersAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var ids = call.Arg<IReadOnlyCollection<Guid>>();
                return Task.FromResult(IdentityUsersLookup.Ok(ids
                    .Select(id => new IdentityUserLookup(IdentityLookupStatus.Found, id, IdentityName, AppRoles.Client))
                    .ToList()));
            });
        _handler = new SendMessageCommandHandler(
            _bookingGrpcClient,
            _currentUserService,
            _messageRepository,
            _conversations,
            new ConversationSupport(_bookingGrpcClient, _identity, _conversations),
            new SilentPublisher(),
            NullLogger<SendMessageCommandHandler>.Instance);
    }

    [Fact]
    public async Task Handle_WhenUserHasAccess_CreatesAndReturnsMessage()
    {
        _bookingGrpcClient
            .ValidateBookingAccessAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(true);
        _bookingGrpcClient
            .CanWriteBookingAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(true);

        _currentUserService.UserId.Returns(UserId);
        _currentUserService.Role.Returns(AppRoles.Client);
        _currentUserService.DisplayName.Returns(TokenEmail);

        var createdMessage = ChatMessage.Create(
            Guid.NewGuid(),
            1,
            UserId.ToString(),
            IdentityName,
            SenderRole.Client,
            "Hello",
            Clock,
            BookingId);

        _messageRepository
            .AppendAsync(Arg.Any<AppendChatMessage>(), Arg.Any<CancellationToken>())
            .Returns(createdMessage);

        var command = new SendMessageCommand(BookingId, "Hello");
        var result = await _handler.Handle(command, CancellationToken.None);

        result.Should().NotBeNull();
        result.BookingId.Should().Be(BookingId);
        result.Text.Should().Be("Hello");
        result.SenderId.Should().Be(UserId.ToString());
        result.SenderName.Should().Be(IdentityName);
        result.SenderRole.Should().Be(nameof(SenderRole.Client));
    }

    [Fact]
    public async Task Handle_WhenUserHasNoAccess_ThrowsForbiddenException()
    {
        _bookingGrpcClient
            .ValidateBookingAccessAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(false);

        var command = new SendMessageCommand(BookingId, "Hello");
        var act = async () => await _handler.Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>()
            .WithMessage("*access*");
        await _messageRepository.DidNotReceive().AppendAsync(Arg.Any<AppendChatMessage>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WhenCanWriteIsFalse_ThrowsForbiddenException()
    {
        _bookingGrpcClient
            .ValidateBookingAccessAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(true);
        _bookingGrpcClient
            .CanWriteBookingAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(false);

        _currentUserService.UserId.Returns(UserId);
        _currentUserService.Role.Returns(AppRoles.Manager);
        _currentUserService.DisplayName.Returns(TokenEmail);

        var command = new SendMessageCommand(BookingId, "Hello");
        var act = async () => await _handler.Handle(command, CancellationToken.None);

        var exception = await act.Should().ThrowAsync<ForbiddenException>();
        exception.Which.StatusCode.Should().Be(403);
        await _messageRepository.DidNotReceive().AppendAsync(Arg.Any<AppendChatMessage>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WhenUserIdIsEmpty_ThrowsForbiddenException()
    {
        _bookingGrpcClient
            .ValidateBookingAccessAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(true);
        _bookingGrpcClient
            .CanWriteBookingAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(true);

        _currentUserService.UserId.Returns(Guid.Empty);
        _currentUserService.Role.Returns(AppRoles.Client);
        _currentUserService.DisplayName.Returns("Test");

        var command = new SendMessageCommand(BookingId, "Hello");
        var act = async () => await _handler.Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>()
            .WithMessage("*Invalid user identity*");
        await _messageRepository.DidNotReceive().AppendAsync(Arg.Any<AppendChatMessage>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_ValidCommand_PersistsMessage()
    {
        _bookingGrpcClient
            .ValidateBookingAccessAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(true);
        _bookingGrpcClient
            .CanWriteBookingAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(true);

        _currentUserService.UserId.Returns(UserId);
        _currentUserService.Role.Returns(AppRoles.Manager);
        _currentUserService.DisplayName.Returns(TokenEmail);

        AppendChatMessage? captured = null;
        _messageRepository
            .AppendAsync(Arg.Any<AppendChatMessage>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                captured = call.Arg<AppendChatMessage>();
                return ChatMessage.Create(
                    Guid.NewGuid(),
                    1,
                    UserId.ToString(),
                    captured.SenderName,
                    SenderRole.Manager,
                    captured.Text,
                    Clock,
                    captured.BookingId,
                    attachments: captured.Attachments);
            });

        var attachmentId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var command = new SendMessageCommand(BookingId, "Test message", new[] { attachmentId.ToString("D") });
        var result = await _handler.Handle(command, CancellationToken.None);

        await _messageRepository.Received(1).AppendAsync(Arg.Any<AppendChatMessage>(), Arg.Any<CancellationToken>());
        captured.Should().NotBeNull();
        captured!.SenderName.Should().Be(IdentityName);
        captured.SenderName.Should().NotBe(TokenEmail);
        captured.ClientName.Should().Be(IdentityName);
        captured.ClientId.Should().Be(ClientId);
        captured.BookingId.Should().Be(BookingId);
        captured.Text.Should().Be("Test message");
        captured.SenderRole.Should().Be(SenderRole.Manager);
        captured.Attachments.Should().NotBeNull();
        captured.Attachments!.Should().ContainSingle(a => a.MediaId == attachmentId);
        result.Attachments.Should().Contain(attachmentId.ToString("D"));
    }

    private sealed class SilentPublisher : IChatEventPublisher
    {
        public Task MessageCreatedAsync(
            Guid conversationId,
            Guid clientId,
            ConversationMessageDto message,
            CancellationToken ct = default) => Task.CompletedTask;

        public Task ReadUpToAsync(
            Guid conversationId,
            Guid clientId,
            string side,
            long seq,
            CancellationToken ct = default) => Task.CompletedTask;

        public Task ConversationUpdatedAsync(Guid conversationId, Guid clientId, CancellationToken ct = default) =>
            Task.CompletedTask;
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
