namespace Recruitment.Application.DTOs;

public record AuditQueryDto
{
    public string? Search { get; init; }
    public string? Action { get; init; }
    public string? EntityType { get; init; }
    public string? EntityId { get; init; }
    public string? Actor { get; init; }
    public DateTimeOffset? FromUtc { get; init; }
    public DateTimeOffset? ToUtc { get; init; }
    public bool FailuresOnly { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 50;
}

public record AuditPageDto(
    IReadOnlyList<AuditEntryDto> Items,
    int TotalCount,
    int Page,
    int PageSize,
    int TotalPages,
    int FailureCount);

public record AuditEntityChipDto(
    string EntityType,
    string EntityId,
    string Label);

public record AuditFacetsDto(
    IReadOnlyList<string> Actions,
    IReadOnlyList<string> EntityTypes,
    IReadOnlyList<AuditEntityChipDto> RecentEntities);

/// <summary>Shared classification helper for failure detection and badge styling across API and Web.</summary>
public static class AuditActionClassifier
{
    public static bool IsFailure(string? action)
    {
        if (string.IsNullOrWhiteSpace(action))
        {
            return false;
        }

        return action.EndsWith("Failed", StringComparison.OrdinalIgnoreCase)
               || action.Contains("Error", StringComparison.OrdinalIgnoreCase);
    }

    public static string BadgeClass(string? action)
    {
        if (string.IsNullOrWhiteSpace(action)) return "bg-secondary";
        if (IsFailure(action) || action.Contains("Deleted", StringComparison.OrdinalIgnoreCase)) return "bg-danger";
        if (action.Contains("Created", StringComparison.OrdinalIgnoreCase)
            || action.Contains("Completed", StringComparison.OrdinalIgnoreCase)
            || action.Contains("Reprocessed", StringComparison.OrdinalIgnoreCase)
            || action.Contains("Registered", StringComparison.OrdinalIgnoreCase)
            || action.Contains("Submitted", StringComparison.OrdinalIgnoreCase)) return "bg-success";
        if (action.Contains("Closed", StringComparison.OrdinalIgnoreCase)
            || action.Contains("Reopened", StringComparison.OrdinalIgnoreCase)
            || action.Contains("Shortlisted", StringComparison.OrdinalIgnoreCase)
            || action.Contains("LoggedIn", StringComparison.OrdinalIgnoreCase)
            || action.Contains("Exported", StringComparison.OrdinalIgnoreCase)) return "bg-warning text-dark";
        if (action.Contains("Updated", StringComparison.OrdinalIgnoreCase)
            || action.Contains("Activated", StringComparison.OrdinalIgnoreCase)
            || action.Contains("Uploaded", StringComparison.OrdinalIgnoreCase)
            || action.Contains("Changed", StringComparison.OrdinalIgnoreCase)
            || action.Contains("Added", StringComparison.OrdinalIgnoreCase)) return "bg-primary";
        return "bg-secondary";
    }
}
