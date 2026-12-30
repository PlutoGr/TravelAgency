namespace TravelAgency.Supplier.Domain.Showcase;

public static class ShowcaseDirectionRules
{
    public const int DefaultSpanDays = 14;
    public const int MaxSpanDays = 92;
    public const int MaxNoteLength = 300;
    public const string DefaultTimeZone = "Europe/Moscow";
    public const string OriginManual = "manual";
    public const string OriginSuggested = "suggested";
    public const string StateActive = "active";
    public const string StateDisabled = "disabled";
    public const string StateExpired = "expired";
    public const string StateWaiting = "waiting";
    public const string LabelExpired = "Отключено по сроку";
    public const string LabelDisabled = "Выключено";
    public const string LabelWaiting = "Ждёт очереди";
    public const string LabelActive = "Обновляется";

    public static bool IsExpired(DateOnly? validUntil, DateOnly today)
        => validUntil is { } until && until < today;

    public static (DateOnly From, DateOnly To) ResolveDepartureRange(
        DateOnly? from, DateOnly? to, DateOnly today)
    {
        DateOnly start;
        DateOnly end;
        if (from is null && to is null)
        {
            start = today;
            end = today.AddDays(DefaultSpanDays);
        }
        else if (from is null)
        {
            start = today;
            end = to!.Value;
        }
        else if (to is null)
        {
            start = from.Value;
            end = from.Value.AddDays(DefaultSpanDays);
        }
        else
        {
            start = from.Value;
            end = to.Value;
        }

        return (start, end);
    }

    public static string? ValidateRange(DateOnly from, DateOnly to)
    {
        if (to < from)
            return "Дата окончания вылета не может быть раньше даты начала.";
        if (to.DayNumber - from.DayNumber > MaxSpanDays)
            return "Диапазон дат вылета не может превышать 92 дня.";
        return null;
    }

    public static string? ValidateNote(string? note)
        => note is { Length: > MaxNoteLength } ? "Заметка не длиннее 300 знаков." : null;

    public static (string State, string Label) Describe(bool enabled, bool expired, bool waiting)
    {
        if (expired)
            return (StateExpired, LabelExpired);
        if (!enabled)
            return (StateDisabled, LabelDisabled);
        if (waiting)
            return (StateWaiting, LabelWaiting);
        return (StateActive, LabelActive);
    }
}
