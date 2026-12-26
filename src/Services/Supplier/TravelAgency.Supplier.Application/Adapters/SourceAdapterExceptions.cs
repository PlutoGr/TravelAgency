namespace TravelAgency.Supplier.Application.Adapters;

/// <summary>Источник временно недоступен: хост повторяет вызов.</summary>
public class SourceUnavailableException : Exception
{
    public SourceUnavailableException(string message) : base(message) { }
    public SourceUnavailableException(string message, Exception inner) : base(message, inner) { }
}

public sealed class SourceTimeoutException : SourceUnavailableException
{
    public SourceTimeoutException(string message) : base(message) { }
}

/// <summary>Источник ограничил частоту: хост останавливает источник до сброса окна.</summary>
public sealed class SourceRateLimitedException : Exception
{
    public SourceRateLimitedException(string message) : base(message) { }
    public TimeSpan? RetryAfter { get; init; }
}

/// <summary>Ответ источника не по контракту: в журнал, без повтора.</summary>
public sealed class SourceContractException : Exception
{
    public SourceContractException(string message) : base(message) { }
    public SourceContractException(string message, Exception inner) : base(message, inner) { }
}
