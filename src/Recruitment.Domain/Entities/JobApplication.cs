using Recruitment.Domain.Common;
using Recruitment.Domain.Enums;

namespace Recruitment.Domain.Entities;

/// <summary>An auditable transition entry on a candidate's job application.</summary>
public sealed record ApplicationStatusChange(
    ApplicationStatus Status,
    DateTimeOffset ChangedAtUtc,
    string ChangedBy,
    string? Note = null);

/// <summary>Details for a scheduled candidate interview attached to a job application.</summary>
public sealed record InterviewSchedule(
    DateTimeOffset ScheduledAtUtc,
    int DurationMinutes,
    string Format,
    string? LocationOrLink,
    string? InterviewerName,
    string? Notes,
    DateTimeOffset ScheduledByUtc,
    string ScheduledBy);

/// <summary>
/// Tracks a candidate's application to an open job description across the hiring pipeline.
/// </summary>
public class JobApplication : Entity
{
    private static readonly string[] AllowedFormats = { "Video", "Phone", "Onsite" };
    private readonly List<ApplicationStatusChange> _history = new();

    public Guid CandidateId { get; private set; }
    public string CandidateName { get; private set; } = string.Empty;
    public Guid JobDescriptionId { get; private set; }
    public string JobTitle { get; private set; } = string.Empty;
    public ApplicationStatus Status { get; private set; } = ApplicationStatus.Applied;
    public double FitScore { get; private set; }
    public string? RecruiterNotes { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;
    public InterviewSchedule? ScheduledInterview { get; private set; }

    public IReadOnlyList<ApplicationStatusChange> StatusHistory => _history;

    public JobApplication(Guid candidateId, string candidateName, Guid jobDescriptionId, string jobTitle, double fitScore, string appliedBy)
    {
        CandidateId = candidateId;
        CandidateName = candidateName;
        JobDescriptionId = jobDescriptionId;
        JobTitle = jobTitle;
        FitScore = Math.Round(Math.Clamp(fitScore, 0, 100), 2);
        Status = ApplicationStatus.Applied;
        UpdatedAtUtc = CreatedAtUtc;
        _history.Add(new ApplicationStatusChange(ApplicationStatus.Applied, CreatedAtUtc, appliedBy, "Application submitted."));
    }

    private JobApplication() { }

    public void UpdateStatus(ApplicationStatus newStatus, string changedBy, string? note = null)
    {
        Status = newStatus;
        UpdatedAtUtc = DateTimeOffset.UtcNow;
        if (!string.IsNullOrWhiteSpace(note))
        {
            RecruiterNotes = note.Trim();
        }

        _history.Add(new ApplicationStatusChange(newStatus, UpdatedAtUtc, changedBy, note?.Trim()));
    }

    public void ScheduleInterview(
        DateTimeOffset scheduledAtUtc,
        int durationMinutes,
        string format,
        string? locationOrLink,
        string? interviewerName,
        string? notes,
        string scheduledBy)
    {
        if (durationMinutes < 15 || durationMinutes > 480)
        {
            throw new DomainException("Interview duration must be between 15 and 480 minutes.");
        }

        var normalizedFormat = AllowedFormats.FirstOrDefault(
            f => string.Equals(f, format?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "Video";

        var cleanLocation = string.IsNullOrWhiteSpace(locationOrLink) ? null : locationOrLink.Trim();
        if (cleanLocation is not null && Uri.TryCreate(cleanLocation, UriKind.Absolute, out var uri))
        {
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                throw new DomainException("Meeting link must use http:// or https://.");
            }
        }
        else if (cleanLocation is not null && cleanLocation.Contains(':') && cleanLocation.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException("Meeting link must use http:// or https://.");
        }

        var now = DateTimeOffset.UtcNow;
        var wasReschedule = ScheduledInterview is not null;
        ScheduledInterview = new InterviewSchedule(
            scheduledAtUtc.ToUniversalTime(),
            durationMinutes,
            normalizedFormat,
            cleanLocation,
            string.IsNullOrWhiteSpace(interviewerName) ? null : interviewerName.Trim(),
            string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
            now,
            scheduledBy);

        if (Status is ApplicationStatus.Applied or ApplicationStatus.Screening or ApplicationStatus.Shortlisted)
        {
            Status = ApplicationStatus.Interview;
        }

        UpdatedAtUtc = now;
        var verb = wasReschedule ? "Interview rescheduled" : "Interview scheduled";
        _history.Add(new ApplicationStatusChange(
            Status,
            now,
            scheduledBy,
            $"{verb} for {scheduledAtUtc.ToUniversalTime():yyyy-MM-dd HH:mm} UTC ({normalizedFormat}, {durationMinutes} min)."));
    }

    public void CancelInterview(string cancelledBy, string? reason = null)
    {
        if (ScheduledInterview is null)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        ScheduledInterview = null;
        UpdatedAtUtc = now;
        var detail = string.IsNullOrWhiteSpace(reason) ? "Interview cancelled." : $"Interview cancelled: {reason.Trim()}";
        _history.Add(new ApplicationStatusChange(Status, now, cancelledBy, detail));
    }

    public void RestoreState(
        ApplicationStatus status,
        string? recruiterNotes,
        DateTimeOffset updatedAtUtc,
        IEnumerable<ApplicationStatusChange> history,
        InterviewSchedule? scheduledInterview = null)
    {
        Status = status;
        RecruiterNotes = recruiterNotes;
        UpdatedAtUtc = updatedAtUtc;
        ScheduledInterview = scheduledInterview;
        _history.Clear();
        _history.AddRange(history);
    }
}
