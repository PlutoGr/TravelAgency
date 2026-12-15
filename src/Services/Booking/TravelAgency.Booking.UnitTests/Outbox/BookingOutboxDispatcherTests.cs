using TravelAgency.Booking.Application.Abstractions;
using TravelAgency.Booking.Application.Features.Bookings;
using TravelAgency.Booking.Application.Outbox;
using TravelAgency.Booking.Domain.Entities;
using TravelAgency.Booking.Domain.Enums;
using TravelAgency.Booking.Domain.Interfaces;

namespace TravelAgency.Booking.UnitTests.Outbox;

public class BookingOutboxDispatcherTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly ListOutboxRepository _repository = new();
    private readonly RecordingChat _chat = new();
    private readonly FakeTime _clock = new(Now);
    private readonly BookingOutboxDispatcher _dispatcher;

    public BookingOutboxDispatcherTests()
    {
        _dispatcher = new BookingOutboxDispatcher(
            _repository,
            new NoopUnitOfWork(),
            _chat,
            _clock,
            new BookingOutboxSettings());
    }

    [Fact]
    public async Task Tk5_PendingBookingCreated_IsDeliveredAndMarkedProcessed()
    {
        var message = Pending("BookingCreated", Payload(), Now.AddMinutes(-2));
        _repository.Add(message);

        await _dispatcher.DispatchOnceAsync(CancellationToken.None);

        _chat.Calls.Should().ContainSingle();
        var call = _chat.Calls[0];
        call.EventKey.Should().Be(BookingCreatedPayload.EventKey(BookingId));
        call.EventType.Should().Be("BookingCreated");
        call.ClientId.Should().Be(ClientId);
        call.BookingId.Should().Be(BookingId);
        call.OccurredAt.Should().Be(Now.AddHours(-1));
        call.DataJson.Should().Contain("Анталья, 7 ночей");
        message.Status.Should().Be(OutboxMessageStatus.Processed);
        message.ProcessedAt.Should().Be(Now);
    }

    [Fact]
    public async Task Tk6_AlreadyProcessed_IsNotRead()
    {
        var message = Pending("BookingCreated", Payload(), Now.AddMinutes(-2));
        message.Complete(Now.AddMinutes(-1));
        _repository.Add(message);

        await _dispatcher.DispatchOnceAsync(CancellationToken.None);

        _chat.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task Tk7_CreatedFalse_IsSuccess()
    {
        var message = Pending("BookingCreated", Payload(), Now.AddMinutes(-2));
        _repository.Add(message);
        _chat.Ack = new SystemMessageAck(false);

        await _dispatcher.DispatchOnceAsync(CancellationToken.None);

        message.Status.Should().Be(OutboxMessageStatus.Processed);
        message.AttemptCount.Should().Be(0);
    }

    [Fact]
    public async Task Tk8_TransientFailures_DoubleTheDelayAndCapAtFiveMinutes()
    {
        var message = Pending("BookingCreated", Payload(), Now.AddMinutes(-2));
        _repository.Add(message);
        _chat.Failure = new ChatDeliveryException("chat down", transient: true);

        var expected = new[] { 5, 10, 20, 40, 80, 160, 300, 300 };
        var moment = Now;
        foreach (var seconds in expected)
        {
            _clock.UtcNow = moment;
            await _dispatcher.DispatchOnceAsync(CancellationToken.None);
            message.Status.Should().Be(OutboxMessageStatus.Pending);
            message.NextAttemptAt.Should().Be(moment.AddSeconds(seconds));
            moment = message.NextAttemptAt!.Value;
        }

        message.AttemptCount.Should().Be(expected.Length);
        _chat.Calls.Should().HaveCount(expected.Length);
    }

    [Fact]
    public async Task Tk9_FutureNextAttempt_StopsThePass()
    {
        var waiting = Pending("BookingCreated", Payload(), Now.AddMinutes(-3));
        waiting.Defer(Now.AddSeconds(-1), TimeSpan.FromMinutes(5));
        var later = Pending("BookingCreated", Payload(Guid.NewGuid()), Now.AddMinutes(-1));
        _repository.Add(waiting);
        _repository.Add(later);

        await _dispatcher.DispatchOnceAsync(CancellationToken.None);

        _chat.Calls.Should().BeEmpty();
        later.Status.Should().Be(OutboxMessageStatus.Pending);
        later.AttemptCount.Should().Be(0);
    }

    [Fact]
    public async Task Tk10_TransientFailure_StopsBeforeLaterEvents()
    {
        var first = Pending("BookingCreated", Payload(), Now.AddMinutes(-3));
        var second = Pending("BookingCreated", Payload(Guid.NewGuid()), Now.AddMinutes(-2));
        var third = Pending("BookingCreated", Payload(Guid.NewGuid()), Now.AddMinutes(-1));
        _repository.Add(first);
        _repository.Add(second);
        _repository.Add(third);
        _chat.Failure = new ChatDeliveryException("unavailable", transient: true);

        await _dispatcher.DispatchOnceAsync(CancellationToken.None);

        _chat.Calls.Should().ContainSingle();
        first.Status.Should().Be(OutboxMessageStatus.Pending);
        second.Status.Should().Be(OutboxMessageStatus.Pending);
        second.AttemptCount.Should().Be(0);
        third.AttemptCount.Should().Be(0);

        _clock.UtcNow = first.NextAttemptAt!.Value;
        _chat.Failure = null;
        await _dispatcher.DispatchOnceAsync(CancellationToken.None);

        _chat.Calls.Select(call => call.BookingId).Should().Equal(
            BookingOf(first),
            BookingOf(first),
            BookingOf(second),
            BookingOf(third));
        first.Status.Should().Be(OutboxMessageStatus.Processed);
        second.Status.Should().Be(OutboxMessageStatus.Processed);
        third.Status.Should().Be(OutboxMessageStatus.Processed);
    }

    [Fact]
    public async Task Tk11_PermanentError_MarksFailedAndContinues()
    {
        var broken = Pending("BookingCreated", Payload(), Now.AddMinutes(-2));
        var next = Pending("BookingCreated", Payload(Guid.NewGuid()), Now.AddMinutes(-1));
        _repository.Add(broken);
        _repository.Add(next);
        _chat.Failure = new ChatDeliveryException("bad argument", transient: false);
        _chat.FailuresLeft = 1;

        await _dispatcher.DispatchOnceAsync(CancellationToken.None);

        broken.Status.Should().Be(OutboxMessageStatus.Failed);
        broken.LastError.Should().Be("bad argument");
        next.Status.Should().Be(OutboxMessageStatus.Processed);
        _chat.Calls.Should().HaveCount(2);
    }

    [Fact]
    public async Task Tk12_BrokenPayload_IsPermanentAndDoesNotCallChat()
    {
        var broken = Pending("BookingCreated", "{", Now.AddMinutes(-2));
        var next = Pending("BookingCreated", Payload(), Now.AddMinutes(-1));
        _repository.Add(broken);
        _repository.Add(next);

        await _dispatcher.DispatchOnceAsync(CancellationToken.None);

        broken.Status.Should().Be(OutboxMessageStatus.Failed);
        broken.LastError.Should().NotBeNullOrWhiteSpace();
        next.Status.Should().Be(OutboxMessageStatus.Processed);
        _chat.Calls.Should().ContainSingle();
    }

    [Fact]
    public async Task Tk13_OtherEventTypes_AreNotReadOrChanged()
    {
        var other = Pending("BookingManagerAssigned", """{"managerId":"x"}""", Now.AddMinutes(-3));
        var created = Pending("BookingCreated", Payload(), Now.AddMinutes(-1));
        _repository.Add(other);
        _repository.Add(created);

        await _dispatcher.DispatchOnceAsync(CancellationToken.None);

        other.Status.Should().Be(OutboxMessageStatus.Pending);
        other.AttemptCount.Should().Be(0);
        created.Status.Should().Be(OutboxMessageStatus.Processed);
        _repository.LastTypes.Should().Equal("BookingCreated");
    }

    [Fact]
    public async Task Tk14_EmptyPass_DoesNothing_AndBatchStopsAtTwenty()
    {
        await _dispatcher.DispatchOnceAsync(CancellationToken.None);
        _chat.Calls.Should().BeEmpty();

        for (var index = 0; index < 21; index++)
            _repository.Add(Pending("BookingCreated", Payload(Guid.NewGuid()), Now.AddMinutes(-30 + index)));

        await _dispatcher.DispatchOnceAsync(CancellationToken.None);

        _chat.Calls.Should().HaveCount(20);
        _repository.Pending("BookingCreated").Should().ContainSingle();
    }

    private static Guid ClientId { get; } = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

    private static Guid BookingId { get; } = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private static string Payload(Guid? bookingId = null)
    {
        var id = bookingId ?? BookingId;
        return $$"""
            {"bookingId":"{{id:D}}","clientId":"{{ClientId:D}}","tourId":"99999999-8888-7777-6666-555555555555","tourTitle":"Анталья, 7 ночей","durationDays":7,"createdAt":"2026-06-01T11:00:00.0000000Z"}
            """;
    }

    private static OutboxMessage Pending(string type, string payload, DateTime createdAt) =>
        OutboxMessage.Create(type, payload, createdAt);

    private static Guid BookingOf(OutboxMessage message) => BookingCreatedPayload.Read(message.Payload).BookingId;

    private sealed class FakeTime(DateTime utcNow) : TimeProvider
    {
        public DateTime UtcNow { get; set; } = utcNow;

        public override DateTimeOffset GetUtcNow() => new(UtcNow, TimeSpan.Zero);
    }

    private sealed class NoopUnitOfWork : IUnitOfWork
    {
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
    }

    private sealed class RecordingChat : IChatSystemMessageClient
    {
        public List<SystemMessageRequest> Calls { get; } = [];

        public SystemMessageAck Ack { get; set; } = new(true);

        public ChatDeliveryException? Failure { get; set; }

        public int FailuresLeft { get; set; } = int.MaxValue;

        public Task<SystemMessageAck> AppendAsync(SystemMessageRequest request, CancellationToken cancellationToken)
        {
            Calls.Add(request);
            if (Failure is not null && FailuresLeft > 0)
            {
                FailuresLeft--;
                throw Failure;
            }

            return Task.FromResult(Ack);
        }
    }

    private sealed class ListOutboxRepository : IOutboxMessageRepository
    {
        private readonly List<OutboxMessage> _messages = [];

        public IReadOnlyList<string> LastTypes { get; private set; } = [];

        public void Add(OutboxMessage message) => _messages.Add(message);

        public void Stage(OutboxMessage message) => _messages.Add(message);

        public IReadOnlyList<OutboxMessage> Pending(string type) =>
            _messages.Where(m => m.EventType == type && m.Status == OutboxMessageStatus.Pending).ToList();

        public Task<IReadOnlyList<OutboxMessage>> GetPendingAsync(int batchSize, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<OutboxMessage>>(
                _messages.Where(m => m.Status == OutboxMessageStatus.Pending).Take(batchSize).ToList());

        public Task<IReadOnlyList<OutboxMessage>> GetPendingByTypesAsync(
            IReadOnlyCollection<string> eventTypes,
            int batchSize,
            CancellationToken ct = default)
        {
            LastTypes = eventTypes.ToList();
            if (eventTypes.Count == 0 || batchSize < 1)
                return Task.FromResult<IReadOnlyList<OutboxMessage>>([]);

            IReadOnlyList<OutboxMessage> page = _messages
                .Where(m => m.Status == OutboxMessageStatus.Pending && eventTypes.Contains(m.EventType))
                .OrderBy(m => m.CreatedAt)
                .ThenBy(m => m.Id)
                .Take(batchSize)
                .ToList();
            return Task.FromResult(page);
        }
    }
}
