using Recruitment.Api.Auth;
using Recruitment.Api.Services;
using Recruitment.Application.Abstractions.Audit;
using Recruitment.Application.Abstractions.Persistence;
using Recruitment.Application.DTOs;
using Recruitment.Application.Mapping;
using Recruitment.Application.Services;
using Recruitment.Domain.Entities;
using System.Text;
using Recruitment.Domain.Rules;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Recruitment.Api.Controllers;

/// <summary>One-click job applications and hiring pipeline tracking for both portals.</summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
public class ApplicationController : ControllerBase
{
    private readonly ITalentRepository _repository;
    private readonly IUserStore _users;
    private readonly IAuditLogger _audit;
    private readonly ICurrentUser _currentUser;

    public ApplicationController(
        ITalentRepository repository,
        IUserStore users,
        IAuditLogger audit,
        ICurrentUser currentUser)
    {
        _repository = repository;
        _users = users;
        _audit = audit;
        _currentUser = currentUser;
    }

    /// <summary>One-click apply for the signed-in candidate.</summary>
    [HttpPost("apply")]
    [Authorize(Policy = RecruitmentPolicies.CandidatePortal)]
    public async Task<ActionResult<JobApplicationDto>> Apply([FromBody] ApplyJobRequestDto request, CancellationToken ct)
    {
        var user = await _users.FindAsync(_currentUser.Username, ct);
        if (user?.CandidateId is not { } candidateId)
        {
            return BadRequest(new { message = "Please upload your resume or complete your profile before applying." });
        }

        var candidate = await _repository.GetCandidateAsync(candidateId, ct);
        if (candidate is null)
        {
            return BadRequest(new { message = "Candidate profile not found. Please upload your resume first." });
        }

        var job = await _repository.GetJobDescriptionAsync(request.JobDescriptionId, ct);
        if (job is null)
        {
            return NotFound(new { message = $"Job description {request.JobDescriptionId} was not found." });
        }

        if (!job.IsOpen)
        {
            return BadRequest(new { message = $"'{job.Title}' is no longer accepting applications." });
        }

        var existing = await _repository.GetApplicationByCandidateAndJobAsync(candidate.Id, job.Id, ct);
        if (existing is not null)
        {
            return Conflict(new { message = $"You have already applied to '{job.Title}'." });
        }

        var fitScore = SkillMatchingRules.CalculateFitScore(candidate, job);
        var application = new JobApplication(candidate.Id, candidate.FullName, job.Id, job.Title, fitScore.Value, _currentUser.Name);
        await _repository.AddApplicationAsync(application, ct);

        await _audit.LogAsync(new AuditEntry(_currentUser.Name, "ApplicationSubmitted", nameof(JobApplication), application.Id.ToString(),
            $"{candidate.FullName} applied to '{job.Title}' (Fit {fitScore.Value:0.#}%)."), ct);

        return Ok(application.ToDto());
    }

    /// <summary>List all applications submitted by the signed-in candidate.</summary>
    [HttpGet("me")]
    [Authorize(Policy = RecruitmentPolicies.CandidatePortal)]
    public async Task<ActionResult<IReadOnlyList<JobApplicationDto>>> Mine(CancellationToken ct)
    {
        var user = await _users.FindAsync(_currentUser.Username, ct);
        if (user?.CandidateId is not { } candidateId)
        {
            return Ok(Array.Empty<JobApplicationDto>());
        }

        var apps = await _repository.ListApplicationsForCandidateAsync(candidateId, ct);
        return Ok(apps.Select(a => a.ToDto()).ToList());
    }

    /// <summary>List applications across all candidates (recruiter pipeline).</summary>
    [HttpGet]
    [Authorize(Policy = RecruitmentPolicies.Recruiters)]
    public async Task<ActionResult<IReadOnlyList<JobApplicationDto>>> ListAll([FromQuery] Guid? jobId = null, CancellationToken ct = default)
    {
        var apps = await _repository.ListApplicationsAsync(jobId, ct);
        return Ok(apps.Select(a => a.ToDto()).ToList());
    }

    /// <summary>Update an application's hiring pipeline stage (recruiter only).</summary>
    [HttpPatch("{id:guid}/status")]
    [Authorize(Policy = RecruitmentPolicies.Recruiters)]
    public async Task<ActionResult<JobApplicationDto>> UpdateStatus(Guid id, [FromBody] UpdateApplicationStatusRequestDto request, CancellationToken ct)
    {
        var application = await _repository.GetApplicationAsync(id, ct);
        if (application is null)
        {
            return NotFound(new { message = $"Application {id} was not found." });
        }

        application.UpdateStatus(request.Status, _currentUser.Name, request.Note);
        await _repository.UpdateApplicationAsync(application, ct);

        await _audit.LogAsync(new AuditEntry(_currentUser.Name, "ApplicationStatusUpdated", nameof(JobApplication), application.Id.ToString(),
            $"{application.CandidateName} -> {request.Status} for '{application.JobTitle}'."), ct);

        return Ok(application.ToDto());
    }

    /// <summary>Move multiple applications to a target stage in a single recruiter action.</summary>
    [HttpPost("bulk-status")]
    [Authorize(Policy = RecruitmentPolicies.Recruiters)]
    public async Task<ActionResult<IReadOnlyList<JobApplicationDto>>> BulkUpdateStatus(
        [FromBody] BulkUpdateApplicationStatusRequestDto request,
        CancellationToken ct)
    {
        if (request.ApplicationIds is null || request.ApplicationIds.Count == 0)
        {
            return BadRequest(new { message = "Select at least one application." });
        }

        var updated = new List<JobApplicationDto>();
        foreach (var appId in request.ApplicationIds.Distinct())
        {
            var application = await _repository.GetApplicationAsync(appId, ct);
            if (application is null)
            {
                continue;
            }

            application.UpdateStatus(request.Status, _currentUser.Name, request.Note);
            await _repository.UpdateApplicationAsync(application, ct);
            updated.Add(application.ToDto());
        }

        await _audit.LogAsync(new AuditEntry(_currentUser.Name, "ApplicationsBulkUpdated", nameof(JobApplication), null,
            $"Moved {updated.Count} application(s) to {request.Status}."), ct);

        return Ok(updated);
    }

    /// <summary>Schedule or reschedule an interview on an application (recruiter only). Moves early-stage applications to Interview.</summary>
    [HttpPut("{id:guid}/interview")]
    [Authorize(Policy = RecruitmentPolicies.Recruiters)]
    public async Task<ActionResult<JobApplicationDto>> ScheduleInterview(
        Guid id,
        [FromBody] ScheduleInterviewRequestDto request,
        CancellationToken ct)
    {
        var application = await _repository.GetApplicationAsync(id, ct);
        if (application is null)
        {
            return NotFound(new { message = $"Application {id} was not found." });
        }

        application.ScheduleInterview(
            request.ScheduledAtUtc,
            request.DurationMinutes,
            request.Format,
            request.LocationOrLink,
            request.InterviewerName,
            request.Notes,
            _currentUser.Name);

        await _repository.UpdateApplicationAsync(application, ct);
        await _audit.LogAsync(new AuditEntry(_currentUser.Name, "InterviewScheduled", nameof(JobApplication), application.Id.ToString(),
            $"Scheduled {application.ScheduledInterview!.Format} interview for {application.CandidateName} ('{application.JobTitle}') at {application.ScheduledInterview.ScheduledAtUtc:yyyy-MM-dd HH:mm} UTC."), ct);

        return Ok(application.ToDto());
    }

    /// <summary>Cancel a scheduled interview on an application (recruiter only).</summary>
    [HttpDelete("{id:guid}/interview")]
    [Authorize(Policy = RecruitmentPolicies.Recruiters)]
    public async Task<ActionResult<JobApplicationDto>> CancelInterview(
        Guid id,
        [FromQuery] string? reason = null,
        CancellationToken ct = default)
    {
        var application = await _repository.GetApplicationAsync(id, ct);
        if (application is null)
        {
            return NotFound(new { message = $"Application {id} was not found." });
        }

        if (application.ScheduledInterview is null)
        {
            return NotFound(new { message = "No interview is currently scheduled for this application." });
        }

        application.CancelInterview(_currentUser.Name, reason);
        await _repository.UpdateApplicationAsync(application, ct);
        await _audit.LogAsync(new AuditEntry(_currentUser.Name, "InterviewCancelled", nameof(JobApplication), application.Id.ToString(),
            $"Cancelled interview for {application.CandidateName} ('{application.JobTitle}')."), ct);

        return Ok(application.ToDto());
    }

    /// <summary>Download an RFC 5545 calendar invite (.ics) for a scheduled interview.</summary>
    [HttpGet("{id:guid}/interview.ics")]
    [Authorize(Policy = RecruitmentPolicies.CandidatePortal)]
    public async Task<IActionResult> DownloadInterviewIcs(Guid id, CancellationToken ct)
    {
        var application = await _repository.GetApplicationAsync(id, ct);
        if (application is null)
        {
            return NotFound(new { message = $"Application {id} was not found." });
        }

        var isRecruiter = RecruitmentRoles.RecruiterRoles.Any(r => _currentUser.IsInRole(r));
        if (!isRecruiter)
        {
            var user = await _users.FindAsync(_currentUser.Username, ct);
            if (user?.CandidateId != application.CandidateId)
            {
                return Forbid();
            }
        }

        if (application.ScheduledInterview is null)
        {
            return NotFound(new { message = "No interview is currently scheduled for this application." });
        }

        var ics = IcsCalendarBuilder.BuildInterviewInvite(application, application.ScheduledInterview);
        var fileName = IcsCalendarBuilder.BuildFileName(application.JobTitle);
        return File(Encoding.UTF8.GetBytes(ics), "text/calendar; charset=utf-8", fileName);
    }
}
