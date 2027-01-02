namespace TravelAgency.Supplier.Application.Adapters;

/// <summary>Группа минутного окна Tourvisor: справочники и описания либо поиск и данные тура.</summary>
public enum SourceHttpGroup
{
    Reference,
    Search
}

/// <summary>
/// Учёт фактических HTTP-запросов и стартов внутри вызова переходника.
/// Хост кладёт приёмник в контекст вызова; переходник сообщает каждый запрос.
/// </summary>
public interface ISourceCallSink
{
    bool Background { get; }

    CancellationToken CallerToken { get; }

    Task AccountHttpAsync(SourceHttpGroup group, CancellationToken cancellationToken);

    void ReportSearchStart();

    void ReportSearchContinue();
}

public static class SourceCallScope
{
    private static readonly AsyncLocal<ISourceCallSink?> CurrentSink = new();
    private static readonly AsyncLocal<bool> DisabledLoad = new();

    public static ISourceCallSink? Sink => CurrentSink.Value;

    public static bool AllowsDisabledLoad => DisabledLoad.Value;

    public static IDisposable Push(ISourceCallSink sink)
    {
        var previous = CurrentSink.Value;
        CurrentSink.Value = sink;
        return new Pop(() => CurrentSink.Value = previous);
    }

    public static IDisposable AllowDisabledLoad()
    {
        var previous = DisabledLoad.Value;
        DisabledLoad.Value = true;
        return new Pop(() => DisabledLoad.Value = previous);
    }

    public static Task AccountHttpAsync(SourceHttpGroup group, CancellationToken cancellationToken)
        => Sink?.AccountHttpAsync(group, cancellationToken) ?? Task.CompletedTask;

    public static void ReportSearchStart() => Sink?.ReportSearchStart();

    public static void ReportSearchContinue() => Sink?.ReportSearchContinue();

    private sealed class Pop(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }
}
