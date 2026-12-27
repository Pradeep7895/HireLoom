using System.Text;
using System.Text.RegularExpressions;
using Recruitment.Domain.Entities;

namespace Recruitment.Application.Services;

/// <summary>
/// Builds RFC 5545 iCalendar (.ics) payloads for scheduled candidate interviews.
/// </summary>
public static class IcsCalendarBuilder
{
    public static string BuildInterviewInvite(JobApplication application, InterviewSchedule interview)
    {
        var start = interview.ScheduledAtUtc.ToUniversalTime();
        var end = start.AddMinutes(interview.DurationMinutes);
        var stamp = DateTimeOffset.UtcNow;

        var descLines = new List<string>
        {
            $"Role: {application.JobTitle}",
            $"Candidate: {application.CandidateName}",
            $"Format: {interview.Format}",
            $"Duration: {interview.DurationMinutes} minutes"
        };
        if (!string.IsNullOrWhiteSpace(interview.InterviewerName))
        {
            descLines.Add($"Interviewer: {interview.InterviewerName}");
        }
        if (!string.IsNullOrWhiteSpace(interview.LocationOrLink))
        {
            descLines.Add($"Link/Location: {interview.LocationOrLink}");
        }
        if (!string.IsNullOrWhiteSpace(interview.Notes))
        {
            descLines.Add($"Notes: {interview.Notes}");
        }

        var summary = $"Interview: {application.JobTitle} - {application.CandidateName}";
        var description = string.Join("\n", descLines);

        var sb = new StringBuilder();
        AppendLine(sb, "BEGIN:VCALENDAR");
        AppendLine(sb, "VERSION:2.0");
        AppendLine(sb, "PRODID:-//HireLoom//Interview Scheduler//EN");
        AppendLine(sb, "CALSCALE:GREGORIAN");
        AppendLine(sb, "METHOD:PUBLISH");
        AppendLine(sb, "BEGIN:VEVENT");
        AppendLine(sb, $"UID:interview-{application.Id:N}@hireloom.local");
        AppendLine(sb, $"DTSTAMP:{FormatUtc(stamp)}");
        AppendLine(sb, $"DTSTART:{FormatUtc(start)}");
        AppendLine(sb, $"DTEND:{FormatUtc(end)}");
        AppendLine(sb, $"SUMMARY:{EscapeText(summary)}");
        AppendLine(sb, $"DESCRIPTION:{EscapeText(description)}");
        if (!string.IsNullOrWhiteSpace(interview.LocationOrLink))
        {
            AppendLine(sb, $"LOCATION:{EscapeText(interview.LocationOrLink)}");
        }
        AppendLine(sb, "STATUS:CONFIRMED");
        AppendLine(sb, "END:VEVENT");
        AppendLine(sb, "END:VCALENDAR");
        return sb.ToString();
    }

    public static string BuildFileName(string jobTitle)
    {
        var slug = Regex.Replace((jobTitle ?? "role").ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');
        if (string.IsNullOrWhiteSpace(slug))
        {
            slug = "role";
        }
        if (slug.Length > 40)
        {
            slug = slug[..40].Trim('-');
        }
        return $"interview-{slug}.ics";
    }

    private static string FormatUtc(DateTimeOffset dto) =>
        dto.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'");

    private static string EscapeText(string value) =>
        value
            .Replace("\\", "\\\\")
            .Replace(";", "\\;")
            .Replace(",", "\\,")
            .Replace("\r\n", "\\n")
            .Replace("\n", "\\n")
            .Replace("\r", "\\n");

    private static void AppendLine(StringBuilder sb, string line)
    {
        sb.Append(line);
        sb.Append("\r\n");
    }
}
