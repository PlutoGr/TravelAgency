using System.Collections.Concurrent;

namespace TravelAgency.Chat.API.Hubs;

/// <summary>
/// Соединения одного экземпляра Chat. «В сети» живёт только в памяти: после перезапуска
/// реестр пуст, время визита читается из базы. Для второго экземпляра нужны подложка
/// SignalR на Redis и реестр в Redis.
/// </summary>
public sealed class ChatConnectionRegistry(TimeProvider clock)
{
    private readonly object _gate = new();
    private readonly SemaphoreSlim _presenceSend = new(1, 1);
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<string, Action>> _aborts = new();
    private readonly Dictionary<Guid, UserSlot> _users = new();
    private readonly Dictionary<string, StaffChatSession> _staff = new();
    private int _staffUsers;
    private long _sequence;
    private int _userOnlineEdges;
    private int _userOfflineEdges;
    private int _visits;
    private readonly Dictionary<Guid, long> _sentUserPresence = new();
    private long _sentAgencyPresence;

    public int UserOnlineEdges
    {
        get { lock (_gate) return _userOnlineEdges; }
    }

    public int UserOfflineEdges
    {
        get { lock (_gate) return _userOfflineEdges; }
    }

    public int Visits
    {
        get { lock (_gate) return _visits; }
    }

    public void RememberStaff(string connectionId, Guid userId, string role, IReadOnlyList<string> rights)
    {
        if (string.IsNullOrEmpty(connectionId) || userId == Guid.Empty)
            return;

        lock (_gate)
            _staff[connectionId] = new StaffChatSession(connectionId, userId, role, rights);
    }

    public void ForgetStaff(string connectionId)
    {
        if (string.IsNullOrEmpty(connectionId))
            return;

        lock (_gate)
            _staff.Remove(connectionId);
    }

    public IReadOnlyList<StaffChatSession> StaffSessions()
    {
        lock (_gate)
            return _staff.Values.ToList();
    }

    public int ConnectionCount(Guid userId)
    {
        lock (_gate)
            return _users.TryGetValue(userId, out var slot) ? slot.Connections.Count : 0;
    }

    public bool IsOnline(Guid userId) => ConnectionCount(userId) > 0;

    public bool IsAgencyOnline
    {
        get { lock (_gate) return _staffUsers > 0; }
    }

    /// <summary>
    /// Рассылка присутствия по одному. Сверка с реестром и отправка идут под одним замком,
    /// чтобы более позднее событие не обгоняло уже отправленное.
    /// </summary>
    public async Task ExclusivePresenceAsync(Func<Task> send)
    {
        await _presenceSend.WaitAsync();
        try
        {
            await send();
        }
        finally
        {
            _presenceSend.Release();
        }
    }

    /// <summary>
    /// Событие с меньшим номером, чем уже рассмотренное, не отправляется.
    /// Иначе более раннее «не в сети» приходит после более позднего и откатывает время визита.
    /// </summary>
    public bool AdmitUserPresence(Guid userId, long sequence, bool online)
    {
        lock (_gate)
        {
            if (_sentUserPresence.TryGetValue(userId, out var sent) && sequence < sent)
                return false;

            _sentUserPresence[userId] = sequence;
            var live = _users.TryGetValue(userId, out var slot) && slot.Connections.Count > 0;
            return live == online;
        }
    }

    public bool AdmitAgencyPresence(long sequence, bool online)
    {
        lock (_gate)
        {
            if (sequence < _sentAgencyPresence)
                return false;

            _sentAgencyPresence = sequence;
            return (_staffUsers > 0) == online;
        }
    }

    public void Register(Guid userId, string connectionId, Action abort)
    {
        var connections = _aborts.GetOrAdd(userId, _ => new ConcurrentDictionary<string, Action>());
        connections[connectionId] = abort;
    }

    public void Unregister(Guid userId, string connectionId)
    {
        if (!_aborts.TryGetValue(userId, out var connections))
            return;

        connections.TryRemove(connectionId, out _);
        if (connections.IsEmpty)
            _aborts.TryRemove(userId, out _);
    }

    public void Abort(Guid userId)
    {
        if (!_aborts.TryGetValue(userId, out var connections))
            return;

        foreach (var abort in connections.Values.ToArray())
        {
            try
            {
                abort();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    /// <summary>Первое соединение пользователя или первый сотрудник агентства.</summary>
    public ChatConnectionChange? Track(Guid userId, string connectionId, ChatConnectionKind kind)
    {
        if (userId == Guid.Empty || string.IsNullOrEmpty(connectionId))
            return null;

        lock (_gate)
        {
            if (!_users.TryGetValue(userId, out var slot))
            {
                slot = new UserSlot(kind);
                _users[userId] = slot;
            }

            if (!slot.Connections.Add(connectionId))
                return null;

            var userCameOnline = slot.Connections.Count == 1;
            var agencyCameOnline = false;
            if (slot.Kind == ChatConnectionKind.Staff && userCameOnline)
            {
                _staffUsers++;
                agencyCameOnline = _staffUsers == 1;
            }

            var notifyUser = userCameOnline && slot.Kind == ChatConnectionKind.Client;
            if (!notifyUser && !agencyCameOnline)
                return null;

            return Emit(
                userId,
                slot.Kind,
                notifyUser,
                userOnline: true,
                agencyEdge: agencyCameOnline,
                agencyOnline: true,
                recordVisit: false,
                lastSeenAt: null);
        }
    }

    /// <summary>Последнее соединение пишет визит. Клиент и агентство уходят из сети только с нуля.</summary>
    public ChatConnectionChange? Untrack(Guid userId, string connectionId)
    {
        if (userId == Guid.Empty || string.IsNullOrEmpty(connectionId))
            return null;

        lock (_gate)
        {
            if (!_users.TryGetValue(userId, out var slot))
                return null;
            if (!slot.Connections.Remove(connectionId))
                return null;
            if (slot.Connections.Count > 0)
                return null;

            _users.Remove(userId);
            var agencyWentOffline = false;
            if (slot.Kind == ChatConnectionKind.Staff)
            {
                _staffUsers--;
                agencyWentOffline = _staffUsers == 0;
            }

            var seenAt = Utc(clock.GetUtcNow());
            return Emit(
                userId,
                slot.Kind,
                notifyUser: slot.Kind == ChatConnectionKind.Client,
                userOnline: false,
                agencyEdge: agencyWentOffline,
                agencyOnline: false,
                recordVisit: true,
                lastSeenAt: seenAt);
        }
    }

    private ChatConnectionChange Emit(
        Guid userId,
        ChatConnectionKind kind,
        bool notifyUser,
        bool userOnline,
        bool agencyEdge,
        bool agencyOnline,
        bool recordVisit,
        DateTime? lastSeenAt)
    {
        var sequence = ++_sequence;
        if (notifyUser && userOnline)
            _userOnlineEdges++;
        if (notifyUser && !userOnline)
            _userOfflineEdges++;
        if (recordVisit)
            _visits++;

        return new ChatConnectionChange(
            sequence,
            userId,
            kind,
            notifyUser,
            userOnline,
            agencyEdge,
            agencyOnline,
            recordVisit,
            lastSeenAt);
    }

    private static DateTime Utc(DateTimeOffset moment)
    {
        var utc = moment.UtcDateTime;
        return utc.Kind == DateTimeKind.Utc ? utc : DateTime.SpecifyKind(utc, DateTimeKind.Utc);
    }

    private sealed class UserSlot(ChatConnectionKind kind)
    {
        public ChatConnectionKind Kind { get; } = kind;
        public HashSet<string> Connections { get; } = new();
    }
}
