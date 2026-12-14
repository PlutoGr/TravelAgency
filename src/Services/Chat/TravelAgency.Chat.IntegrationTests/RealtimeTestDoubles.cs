using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Serilog.Core;
using Serilog.Events;
using TravelAgency.Chat.API.Hubs;
using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.DTOs;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Chat.IntegrationTests;

public sealed record PublishedChatEvent(string Name, Guid ConversationId, Guid? ClientId, ConversationMessageDto? Message);

public sealed class ChatEventProbe
{
    public Exception? Failure { get; set; }

    public ConcurrentQueue<PublishedChatEvent> Published { get; } = new();

    public void Reset()
    {
        while (Published.TryDequeue(out _))
        {
        }
    }
}

public sealed class ProbeChatEventPublisher(SignalRChatEventPublisher inner, ChatEventProbe probe) : IChatEventPublisher
{
    public Task MessageCreatedAsync(
        Guid conversationId,
        Guid clientId,
        ConversationMessageDto message,
        CancellationToken ct = default)
    {
        probe.Published.Enqueue(new PublishedChatEvent("MessageCreated", conversationId, clientId, message));
        return Next(() => inner.MessageCreatedAsync(conversationId, clientId, message, ct));
    }

    public Task ReadUpToAsync(
        Guid conversationId,
        Guid clientId,
        string side,
        long seq,
        CancellationToken ct = default) =>
        Next(() => inner.ReadUpToAsync(conversationId, clientId, side, seq, ct));

    public Task ConversationUpdatedAsync(Guid conversationId, Guid clientId, CancellationToken ct = default)
    {
        probe.Published.Enqueue(new PublishedChatEvent("ConversationUpdated", conversationId, clientId, null));
        return Next(() => inner.ConversationUpdatedAsync(conversationId, clientId, ct));
    }

    private Task Next(Func<Task> call) =>
        probe.Failure is null ? call() : Task.FromException(probe.Failure);
}

public sealed class MemorySessionRevocationStore : ISessionRevocationStore
{
    private readonly ConcurrentDictionary<Guid, SessionRevocationEntry> _entries = new();

    public Task SetAsync(Guid userId, long version, bool blocked, TimeSpan ttl, CancellationToken cancellationToken = default)
    {
        _entries[userId] = new SessionRevocationEntry(version, blocked);
        return Task.CompletedTask;
    }

    public Task<SessionRevocationEntry?> GetAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        _entries.TryGetValue(userId, out var entry);
        return Task.FromResult(entry);
    }

    public Task PublishAsync(Guid userId, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public void Revoke(Guid userId) => _entries[userId] = new SessionRevocationEntry(2, true);

    public void Clear() => _entries.Clear();
}

public sealed class ManualSessionRevocationListener : ISessionRevocationListener
{
    private Action<Guid>? _onRevoked;

    public Task ListenAsync(Action<Guid> onRevoked, CancellationToken cancellationToken)
    {
        _onRevoked = onRevoked;
        return Task.Delay(Timeout.Infinite, cancellationToken);
    }

    public void Push(Guid userId)
    {
        if (_onRevoked is null)
            throw new InvalidOperationException("Подписчик отзыва сессии ещё не запущен.");

        _onRevoked(userId);
    }
}

/// <summary>Задерживает запись визита, чтобы проверить гонку переподключения.</summary>
public sealed class PresenceVisitGate
{
    private readonly object _gate = new();
    private TaskCompletionSource? _hold;
    private TaskCompletionSource? _entered;
    private int _blockedCalls;
    private int _seenCalls;

    public void Hold()
    {
        lock (_gate)
            Arm(int.MaxValue);
    }

    /// <summary>Задерживает только ближайшую запись визита. Следующие проходят сразу.</summary>
    public void HoldNext()
    {
        lock (_gate)
            Arm(1);
    }

    private void Arm(int blockedCalls)
    {
        _blockedCalls = blockedCalls;
        _seenCalls = 0;
        _entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public async Task WaitForEntryAsync(CancellationToken cancellationToken = default)
    {
        Task task;
        lock (_gate)
            task = _entered?.Task ?? Task.CompletedTask;

        await task.WaitAsync(cancellationToken);
    }

    public void Release()
    {
        TaskCompletionSource? hold;
        TaskCompletionSource? entered;
        lock (_gate)
        {
            hold = _hold;
            entered = _entered;
            _hold = null;
            _entered = null;
            _blockedCalls = 0;
            _seenCalls = 0;
        }

        entered?.TrySetResult();
        hold?.TrySetResult();
    }

    public async Task WaitIfHeldAsync()
    {
        TaskCompletionSource? hold;
        TaskCompletionSource? entered;
        lock (_gate)
        {
            if (_hold is null || _seenCalls >= _blockedCalls)
            {
                _seenCalls++;
                return;
            }

            _seenCalls++;
            hold = _hold;
            entered = _entered;
        }

        entered?.TrySetResult();
        if (hold is not null)
            await hold.Task;
    }
}

public sealed class GatedPresenceRepository(IChatPresenceRepository inner, PresenceVisitGate gate) : IChatPresenceRepository
{
    public async Task RecordVisitAsync(Guid userId, DateTime lastSeenAtUtc, bool isStaff, CancellationToken ct = default)
    {
        await gate.WaitIfHeldAsync();
        await inner.RecordVisitAsync(userId, lastSeenAtUtc, isStaff, ct);
    }

    public Task<DateTime?> LatestStaffVisitAsync(CancellationToken ct = default) => inner.LatestStaffVisitAsync(ct);

    public Task<DateTime?> FindVisitAsync(Guid userId, CancellationToken ct = default) => inner.FindVisitAsync(userId, ct);
}

public sealed class CollectingSerilogSink(CollectingLoggerProvider logs) : ILogEventSink
{
    public void Emit(LogEvent logEvent)
    {
        if (logEvent.Level < LogEventLevel.Error)
            return;

        logs.Add(logEvent.RenderMessage());
    }
}

public sealed class CollectingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<string> _errors = new();

    public void Clear() => _errors.Clear();

    public void Add(string line) => _errors.Enqueue(line);

    public IReadOnlyList<string> Errors => _errors.ToArray();

    public ILogger CreateLogger(string categoryName) => new CollectingLogger(categoryName, _errors);

    public void Dispose()
    {
    }

    private sealed class CollectingLogger(string category, ConcurrentQueue<string> errors) : ILogger
    {
        public IDisposable BeginScope<TState>(TState state) where TState : notnull => Noop.Instance;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel < LogLevel.Error)
                return;

            errors.Enqueue(category + ": " + formatter(state, exception));
        }
    }

    private sealed class Noop : IDisposable
    {
        public static readonly Noop Instance = new();
        public void Dispose()
        {
        }
    }
}
