using Recruitment.Application.Services;
using Recruitment.Domain.Common;
using Recruitment.Domain.Entities;
using Recruitment.Domain.Enums;
using Xunit;

namespace Recruitment.UnitTests;

public class InterviewSchedulingTests
{
    [Fact]
    public void ScheduleInterview_PromotesEarlyStageAndRecordsHistory()
    {
        var app = new JobApplication(Guid.NewGuid(), "Priya Nair", Guid.NewGuid(), "Senior .NET Engineer", 88.5, "priya");
        var when = new DateTimeOffset(2026, 12, 29, 10, 30, 0, TimeSpan.Zero);

        app.ScheduleInterview(when, 60, "video", "https://meet.example.com/abc", "Alex", "System design round", "recruiter");

        Assert.Equal(ApplicationStatus.Interview, app.Status);
        Assert.NotNull(app.ScheduledInterview);
        Assert.Equal("Video", app.ScheduledInterview!.Format);
        Assert.Equal(60, app.ScheduledInterview.DurationMinutes);
        Assert.Equal(when, app.ScheduledInterview.ScheduledAtUtc);
        Assert.Equal(2, app.StatusHistory.Count);
        Assert.Contains("Interview scheduled", app.StatusHistory[^1].Note);
    }

    [Fact]
    public void ScheduleInterview_RejectsInvalidDurationAndUnsafeLink()
    {
        var app = new JobApplication(Guid.NewGuid(), "Priya Nair", Guid.NewGuid(), "Backend Engineer", 75, "priya");
        var when = DateTimeOffset.UtcNow.AddDays(1);

        Assert.Throws<DomainException>(() =>
            app.ScheduleInterview(when, 5, "Video", null, null, null, "recruiter"));

        Assert.Throws<DomainException>(() =>
            app.ScheduleInterview(when, 600, "Video", null, null, null, "recruiter"));

        Assert.Throws<DomainException>(() =>
            app.ScheduleInterview(when, 45, "Video", "javascript:alert(1)", null, null, "recruiter"));
    }

    [Fact]
    public void ScheduleInterview_DoesNotDowngradeOfferStatus()
    {
        var app = new JobApplication(Guid.NewGuid(), "Priya Nair", Guid.NewGuid(), "Backend Engineer", 92, "priya");
        app.UpdateStatus(ApplicationStatus.Offer, "recruiter", "Offer extended");

        app.ScheduleInterview(DateTimeOffset.UtcNow.AddDays(2), 30, "Phone", "+1 555 0100", "VP", "Closing call", "recruiter");

        Assert.Equal(ApplicationStatus.Offer, app.Status);
        Assert.NotNull(app.ScheduledInterview);
    }

    [Fact]
    public void CancelInterview_ClearsScheduleAndLogsHistory()
    {
        var app = new JobApplication(Guid.NewGuid(), "Priya Nair", Guid.NewGuid(), "Backend Engineer", 80, "priya");
        app.ScheduleInterview(DateTimeOffset.UtcNow.AddDays(1), 45, "Onsite", "Room 3B", "Sam", null, "recruiter");

        app.CancelInterview("recruiter", "Panel unavailable");

        Assert.Null(app.ScheduledInterview);
        Assert.Contains("Panel unavailable", app.StatusHistory[^1].Note);
    }

    [Fact]
    public void IcsCalendarBuilder_ProducesValidEscapedRfc5545Invite()
    {
        var app = new JobApplication(Guid.NewGuid(), "Nair, Priya", Guid.NewGuid(), "Senior; .NET, Engineer", 90, "priya");
        var when = new DateTimeOffset(2026, 12, 30, 14, 0, 0, TimeSpan.Zero);
        app.ScheduleInterview(when, 45, "Video", "https://meet.example.com/room?a=1", "Alex Rivera", "Bring portfolio\nQ&A", "recruiter");

        var ics = IcsCalendarBuilder.BuildInterviewInvite(app, app.ScheduledInterview!);

        Assert.Contains("BEGIN:VCALENDAR\r\n", ics);
        Assert.Contains("PRODID:-//HireLoom//Interview Scheduler//EN\r\n", ics);
        Assert.Contains("VERSION:2.0\r\n", ics);
        Assert.Contains("BEGIN:VEVENT\r\n", ics);
        Assert.Contains("DTSTART:20261230T140000Z\r\n", ics);
        Assert.Contains("DTEND:20261230T144500Z\r\n", ics);
        Assert.Contains("SUMMARY:Interview: Senior\\; .NET\\, Engineer - Nair\\, Priya\r\n", ics);
        Assert.Contains("Bring portfolio\\nQ&A", ics);
        Assert.Contains("LOCATION:https://meet.example.com/room?a=1\r\n", ics);
        Assert.Contains("END:VCALENDAR\r\n", ics);
        Assert.Equal("interview-senior-net-engineer.ics", IcsCalendarBuilder.BuildFileName("Senior; .NET, Engineer"));
    }
}
