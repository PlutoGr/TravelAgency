namespace TravelAgency.Booking.Application.Outbox;

public static class OutboxRetry
{
    public static readonly TimeSpan Initial = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan Maximum = TimeSpan.FromMinutes(5);

    public static TimeSpan DelayForAttempt(int attemptCount)
    {
        if (attemptCount < 1)
            throw new ArgumentOutOfRangeException(nameof(attemptCount));

        var seconds = (int)Initial.TotalSeconds;
        var cap = (int)Maximum.TotalSeconds;
        for (var step = 1; step < attemptCount; step++)
        {
            if (seconds >= cap / 2)
                return Maximum;

            seconds *= 2;
        }

        return TimeSpan.FromSeconds(seconds);
    }
}
