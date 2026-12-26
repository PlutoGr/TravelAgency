namespace TravelAgency.Supplier.Application.Admin;

public sealed record BudgetShareDto(int Visitors, int Background, int Actualization);

public sealed record SourceBudgetStateDto(
    string Day,
    int DailyBudget,
    int UsedVisitors,
    int UsedBackground,
    int UsedActualization,
    int LimitVisitors,
    int LimitBackground,
    int LimitActualization);

public sealed record SourceScheduleDto(
    Guid Id,
    string JobKind,
    int? IntervalMinutes,
    string? DailyAt,
    bool Enabled,
    DateTimeOffset? NextRunAt);

public sealed record SourceAdminDto(
    Guid Id,
    string Code,
    string Kind,
    string AdapterType,
    string Name,
    bool Enabled,
    int Priority,
    int PerMinuteLimit,
    int MaxConcurrentSearches,
    int DailyBudget,
    BudgetShareDto BudgetShares,
    string BudgetTimezone,
    DateTimeOffset? DisabledUntil,
    bool CircuitOpen,
    SourceBudgetStateDto Budget,
    IReadOnlyList<SourceScheduleDto> Schedules);

public sealed record UpdateSourceScheduleRequest(
    string JobKind,
    int? IntervalMinutes,
    string? DailyAt,
    bool Enabled);

public sealed record UpdateSourceRequest(
    bool? Enabled,
    int? Priority,
    int? PerMinuteLimit,
    int? MaxConcurrentSearches,
    int? DailyBudget,
    BudgetShareDto? BudgetShares,
    string? BudgetTimezone,
    IReadOnlyList<UpdateSourceScheduleRequest>? Schedules);

public sealed record StartRunRequest(string JobKind);

public sealed record StartRunResponse(Guid RunId);

public sealed record SourceRunDto(
    Guid Id,
    Guid SourceId,
    string SourceCode,
    string JobKind,
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt,
    string Status,
    int ItemsIn,
    int ItemsUpserted,
    int RequestsUsed,
    string? ErrorKind,
    string? ErrorMessage);

public sealed record SourceRunListDto(IReadOnlyList<SourceRunDto> Items, int Total, int Page, int PageSize);

public sealed record SourceMetricsDto(
    string Source,
    int Requests,
    int Failures,
    int BudgetUsedVisitors,
    int BudgetUsedBackground,
    int BudgetUsedActualization,
    double? AverageLatencyMs);

public sealed record AdminMetricsDto(
    string Day,
    IReadOnlyList<SourceMetricsDto> Sources,
    int RunsSucceeded,
    int RunsFailed,
    int RequestsUsed);
