using Recruitment.Domain.Enums;

namespace Recruitment.Application.DTOs;

public record ApplyJobRequestDto(Guid JobDescriptionId);

public record UpdateApplicationStatusRequestDto(ApplicationStatus Status, string? Note = null);

public record BulkUpdateApplicationStatusRequestDto(
    IReadOnlyList<Guid> ApplicationIds,
    ApplicationStatus Status,
    string? Note = null);

public record ApplicationStatusChangeDto(
    ApplicationStatus Status,
    DateTimeOffset ChangedAtUtc,
    string ChangedBy,
    string? Note);

public record InterviewScheduleDto(
    DateTimeOffset ScheduledAtUtc,
    int DurationMinutes,
    string Format,
    string? LocationOrLink,
    string? InterviewerName,
    string? Notes,
    DateTimeOffset ScheduledByUtc,
    string ScheduledBy);

public record ScheduleInterviewRequestDto(
    DateTimeOffset ScheduledAtUtc,
    int DurationMinutes = 45,
    string Format = "Video",
    string? LocationOrLink = null,
    string? InterviewerName = null,
    string? Notes = null);

public record JobApplicationDto(
    Guid Id,
    Guid CandidateId,
    string CandidateName,
    Guid JobDescriptionId,
    string JobTitle,
    ApplicationStatus Status,
    double FitScore,
    string? RecruiterNotes,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    IReadOnlyList<ApplicationStatusChangeDto> StatusHistory,
    InterviewScheduleDto? ScheduledInterview = null);
