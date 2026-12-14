namespace TravelAgency.Chat.API.Hubs;

/// <summary>Не чаще одного «печатает» в 3 секунды на соединение и чат. Ничего не хранит дольше соединения.</summary>
public sealed class TypingGate
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(3);
    private readonly object _gate = new();
    private readonly Dictionary<(string ConnectionId, Guid ConversationId), DateTimeOffset> _last = new();

    public bool TryAdmit(string connectionId, Guid conversationId, TimeProvider clock)
    {
        var now = clock.GetUtcNow();
        var key = (connectionId, conversationId);
        lock (_gate)
        {
            if (_last.TryGetValue(key, out var last) && now - last < Interval)
                return false;

            _last[key] = now;
            return true;
        }
    }

    public void Forget(string connectionId)
    {
        lock (_gate)
        {
            var stale = _last.Keys.Where(key => key.ConnectionId == connectionId).ToArray();
            foreach (var key in stale)
                _last.Remove(key);
        }
    }
}
