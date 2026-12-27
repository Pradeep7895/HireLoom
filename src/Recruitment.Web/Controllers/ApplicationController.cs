using Recruitment.Application.DTOs;
using Recruitment.Domain.Enums;
using Recruitment.Web.Auth;
using Recruitment.Web.Models;
using Recruitment.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Recruitment.Web.Controllers;

/// <summary>Recruiter Application Pipeline — Table and Kanban board with drag-and-drop, bulk actions, and candidate drawer.</summary>
[Authorize(Roles = WebRoles.RecruiterPortal)]
public class ApplicationController : Controller
{
    private readonly RecruitmentApiClient _api;

    public ApplicationController(RecruitmentApiClient api) => _api = api;

    public async Task<IActionResult> Index(Guid? jobId = null, CancellationToken ct = default)
    {
        var vm = new ApplicationPipelineViewModel { SelectedJobId = jobId };
        try
        {
            vm.Jobs = await _api.GetJobDescriptionsAsync(includeClosed: true, ct);
            vm.Applications = await _api.GetAllApplicationsAsync(jobId, ct);
            vm.Candidates = await _api.GetCandidatesAsync(ct);
            vm.Reviews = await _api.GetAllRecruiterReviewsAsync(ct);
        }
        catch (HttpRequestException ex)
        {
            TempData["Error"] = $"Backend API unreachable: {ex.Message}. Start the Recruitment.Api project.";
        }

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateStatus(Guid id, ApplicationStatus status, string? note, Guid? filterJobId, CancellationToken ct)
    {
        var (updated, error) = await _api.UpdateApplicationStatusAsync(id, new UpdateApplicationStatusRequestDto(status, note), ct);
        TempData[updated is not null ? "Message" : "Error"] = updated is not null
            ? $"Updated {updated.CandidateName}'s status to {updated.Status}."
            : error ?? "Could not update status.";
        return RedirectToAction(nameof(Index), new { jobId = filterJobId });
    }

    /// <summary>AJAX stage transition powering Kanban drag-and-drop and quick Next Stage button.</summary>
    [HttpPatch]
    public async Task<IActionResult> MoveStage(Guid id, [FromBody] UpdateApplicationStatusRequestDto dto, CancellationToken ct)
    {
        var (updated, error) = await _api.UpdateApplicationStatusAsync(id, dto, ct);
        return updated is null ? BadRequest(new { message = error ?? "Could not update stage." }) : Ok(updated);
    }

    /// <summary>Bulk move multiple selected applications to a target stage.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> BulkUpdateStatus(
        List<Guid> applicationIds,
        ApplicationStatus status,
        string? note,
        Guid? filterJobId,
        CancellationToken ct)
    {
        if (applicationIds is null || applicationIds.Count == 0)
        {
            TempData["Error"] = "Select at least one application first.";
            return RedirectToAction(nameof(Index), new { jobId = filterJobId });
        }

        var (updated, error) = await _api.BulkUpdateApplicationStatusAsync(
            new BulkUpdateApplicationStatusRequestDto(applicationIds, status, note), ct);
        TempData[updated is not null ? "Message" : "Error"] = updated is not null
            ? $"Moved {updated.Count} application(s) to {status}."
            : error ?? "Bulk update failed.";
        return RedirectToAction(nameof(Index), new { jobId = filterJobId });
    }

    /// <summary>AJAX endpoint to schedule or reschedule an interview on an application.</summary>
    [HttpPut]
    public async Task<IActionResult> ScheduleInterview(Guid id, [FromBody] ScheduleInterviewRequestDto dto, CancellationToken ct)
    {
        var (updated, error) = await _api.ScheduleInterviewAsync(id, dto, ct);
        return updated is null ? BadRequest(new { message = error ?? "Could not schedule interview." }) : Ok(updated);
    }

    /// <summary>AJAX endpoint to cancel a scheduled interview.</summary>
    [HttpDelete]
    public async Task<IActionResult> CancelInterview(Guid id, string? reason = null, CancellationToken ct = default)
    {
        var (updated, error) = await _api.CancelInterviewAsync(id, reason, ct);
        return updated is null ? BadRequest(new { message = error ?? "Could not cancel interview." }) : Ok(updated);
    }

    /// <summary>Downloads the RFC 5545 .ics calendar invite for a scheduled interview.</summary>
    [HttpGet]
    public async Task<IActionResult> InterviewIcs(Guid id, CancellationToken ct)
    {
        var file = await _api.DownloadInterviewIcsAsync(id, ct);
        return file is null
            ? NotFound()
            : File(file.Value.Bytes, "text/calendar; charset=utf-8", file.Value.FileName);
    }
}
