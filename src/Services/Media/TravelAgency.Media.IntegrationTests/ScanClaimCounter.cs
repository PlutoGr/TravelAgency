using TravelAgency.Media.Application.Interfaces;

namespace TravelAgency.Media.IntegrationTests;

/// <summary>
/// В обычных тестах попытка захвата сразу продолжается.
/// ТК-11 включает ожидание, чтобы вторая попытка успела встать в очередь до обновления строки.
/// </summary>
public sealed class ScanClaimCounter : IScanClaimObserver
{
    private readonly object _gate = new();
    private bool _armed;
    private int _waiting;
    private int _attempted;
    private TaskCompletionSource _bothWaiting = NewSignal();
    private TaskCompletionSource _release = NewSignal();
    private readonly List<(int AtLeast, TaskCompletionSource Done)> _waiters = [];

    public void Arm()
    {
        lock (_gate)
        {
            _armed = true;
            _waiting = 0;
            _attempted = 0;
            _bothWaiting = NewSignal();
            _release = NewSignal();
            _waiters.Clear();
        }
    }

    public Task BeforeClaimAsync()
    {
        Task wait;
        lock (_gate)
        {
            if (!_armed)
                return Task.CompletedTask;

            _waiting++;
            if (_waiting >= 2)
                _bothWaiting.TrySetResult();
            wait = _release.Task;
        }

        return wait;
    }

    public void OnClaimAttempted()
    {
        lock (_gate)
        {
            _attempted++;
            foreach (var waiter in _waiters)
            {
                if (_attempted >= waiter.AtLeast)
                    waiter.Done.TrySetResult();
            }
        }
    }

    public Task WaitUntilBothAreClaimingAsync()
    {
        lock (_gate)
            return _bothWaiting.Task;
    }

    public void ReleaseClaims()
    {
        TaskCompletionSource release;
        lock (_gate)
        {
            _armed = false;
            release = _release;
        }

        release.TrySetResult();
    }

    public Task WaitAsync(int atLeast)
    {
        lock (_gate)
        {
            if (_attempted >= atLeast)
                return Task.CompletedTask;

            var done = NewSignal();
            _waiters.Add((atLeast, done));
            return done.Task;
        }
    }

    private static TaskCompletionSource NewSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);
}
