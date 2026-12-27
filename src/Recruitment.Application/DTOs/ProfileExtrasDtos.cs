using Recruitment.Domain.Enums;

namespace Recruitment.Application.DTOs;

public record SocialLinksDto(string? GitHubUrl = null, string? LinkedInUrl = null, string? PortfolioUrl = null);

public record JobPreferencesDto(
    WorkMode? PreferredWorkMode = null,
    string? TargetRoles = null,
    string? PreferredLocations = null,
    string? NoticePeriod = null,
    string? ExpectedSalaryRange = null,
    bool OpenToWork = false);

public record NotificationItemDto(
    string Kind,
    string Title,
    string Message,
    DateTimeOffset TimestampUtc,
    string? LinkUrl = null);

public record CandidateDataExportDto(
    DateTimeOffset ExportedAtUtc,
    UserProfileDto Account,
    CandidateDto? Profile,
    IReadOnlyList<ResumeVersionDto> Resumes,
    IReadOnlyList<JobApplicationDto> Applications,
    IReadOnlyList<Guid> SavedJobIds,
    IReadOnlyList<NotificationItemDto> Notifications);
