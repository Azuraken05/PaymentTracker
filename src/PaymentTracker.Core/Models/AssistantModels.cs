namespace PaymentTracker.Core.Models;

public enum AssistantRouteType
{
    Aggregate = 0,
    Search = 1,
    Hybrid = 2
}

public sealed record AssistantCitation(
    string EntityType,
    string Id,
    string Label,
    string? RoomId = null,
    string? SectionId = null);

public sealed record AssistantUsage(
    int TokensIn,
    int TokensOut);

public sealed record AssistantQuotaInfo(
    int Used,
    int Limit,
    long ResetsAt,
    string PlanLabel,
    bool Enabled = true,
    string? DisabledReason = null,
    bool ConsentAccepted = false);

public sealed record AssistantAskRequest(
    string Question,
    string? RoomId = null,
    string? OrgId = null,
    bool CrossRoom = false);

public sealed record AssistantAskResponse(
    string Answer,
    IReadOnlyList<AssistantCitation> Citations,
    string Route,
    AssistantUsage Usage,
    AssistantQuotaInfo Quota,
    string ModelId,
    bool FromCache = false);

public sealed class AssistantQueryLog
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string? OrgId { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string? RoomId { get; set; }
    public string Question { get; set; } = string.Empty;
    public string AnswerPreview { get; set; } = string.Empty;
    public string RouteType { get; set; } = nameof(AssistantRouteType.Hybrid);
    public string RowsCited { get; set; } = string.Empty;
    public int TokensIn { get; set; }
    public int TokensOut { get; set; }
    public string ModelId { get; set; } = string.Empty;
    public long CreatedAt { get; set; } = DateTime.UtcNow.Ticks;
}

public sealed record OrgAssistantSettingsDto(
    bool AssistantEnabled,
    string AllowedRoles,
    bool ConsentAccepted);
