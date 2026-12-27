using Recruitment.Application.DTOs;
using Recruitment.Web.Auth;
using Recruitment.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Recruitment.Web.Controllers;

/// <summary>
/// Candidate ("user") portal — structured editable profile, resume version management,
/// personalized job matches with one-click apply, application tracker, and AI Career Coach.
/// </summary>
[Authorize(Roles = WebRoles.Candidate)]
public class PortalController : Controller
{
    private readonly RecruitmentApiClient _api;

    public PortalController(RecruitmentApiClient api) => _api = api;

    public async Task<IActionResult> Index(CancellationToken ct)
    {
        try
        {
            ViewBag.Notifications = await _api.GetMyNotificationsAsync(ct);
            ViewBag.Profile = await _api.GetMyProfileAsync(ct);
        }
        catch
        {
            ViewBag.Notifications = Array.Empty<NotificationItemDto>();
            ViewBag.Profile = null;
        }

        return View();
    }

    /// <summary>The candidate's rich structured profile with inline editing, preferences, privacy, and resume history.</summary>
    public async Task<IActionResult> Profile(bool edit = false, CancellationToken ct = default)
    {
        ViewBag.StartEditing = edit;
        try
        {
            ViewBag.Resumes = await _api.GetMyResumesAsync(ct);
            ViewBag.Notifications = await _api.GetMyNotificationsAsync(ct);
            return View(await _api.GetMyProfileAsync(ct));
        }
        catch (HttpRequestException ex)
        {
            TempData["Error"] = $"Backend API unreachable: {ex.Message}. Start the Recruitment.Api project.";
            ViewBag.Resumes = Array.Empty<ResumeVersionDto>();
            ViewBag.Notifications = Array.Empty<NotificationItemDto>();
            return View((CandidateDto?)null);
        }
    }

    /// <summary>AJAX inline profile save endpoint forwarding to PUT /api/candidate/me.</summary>
    [HttpPost]
    public async Task<IActionResult> SaveProfile([FromBody] UpdateCandidateProfileDto dto, CancellationToken ct)
    {
        var (profile, error) = await _api.UpdateMyProfileAsync(dto, ct);
        if (profile is null)
        {
            return BadRequest(new { message = error ?? "Could not save profile." });
        }

        return Ok(profile);
    }

    /// <summary>Open roles enriched with real-time match badges and one-click Apply.</summary>
    public async Task<IActionResult> Jobs(CancellationToken ct)
    {
        try
        {
            return View(await _api.GetJobMatchesAsync(ct));
        }
        catch (HttpRequestException ex)
        {
            TempData["Error"] = $"Backend API unreachable: {ex.Message}. Start the Recruitment.Api project.";
            return View(Array.Empty<JobMatchPreviewDto>());
        }
    }

    /// <summary>One-click job application submit.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Apply(Guid jobId, CancellationToken ct)
    {
        var (app, error) = await _api.ApplyAsync(jobId, ct);
        if (app is null)
        {
            TempData["Error"] = error ?? "Could not submit application.";
            return RedirectToAction(nameof(Jobs));
        }

        TempData["Message"] = $"Applied to '{app.JobTitle}'! Track your status in My Applications.";
        return RedirectToAction(nameof(Applications));
    }

    /// <summary>Candidate application tracker with visual pipeline stepper.</summary>
    public async Task<IActionResult> Applications(CancellationToken ct)
    {
        try
        {
            return View(await _api.GetMyApplicationsAsync(ct));
        }
        catch (HttpRequestException ex)
        {
            TempData["Error"] = $"Backend API unreachable: {ex.Message}. Start the Recruitment.Api project.";
            return View(Array.Empty<JobApplicationDto>());
        }
    }

    /// <summary>AI Career Coach — ATS Resume Optimizer, Skill-Gap Roadmap, and Mock Interview Practice.</summary>
    public async Task<IActionResult> Coach(Guid? jobId = null, CancellationToken ct = default)
    {
        ViewBag.SelectedJobId = jobId;
        try
        {
            var jobs = await _api.GetJobDescriptionsAsync(includeClosed: false, ct);
            ViewBag.HasProfile = await _api.GetMyProfileAsync(ct) is not null;
            return View(jobs);
        }
        catch (HttpRequestException ex)
        {
            TempData["Error"] = $"Backend API unreachable: {ex.Message}. Start the Recruitment.Api project.";
            ViewBag.HasProfile = false;
            return View(Array.Empty<JobDescriptionDto>());
        }
    }

    [HttpPost]
    public async Task<IActionResult> CoachTips(Guid jobId, CancellationToken ct)
    {
        var (tips, error) = await _api.GetResumeTipsAsync(jobId, ct);
        return tips is null ? BadRequest(new { message = error }) : Ok(tips);
    }

    [HttpPost]
    public async Task<IActionResult> CoachQuestions(Guid jobId, CancellationToken ct)
    {
        var (kit, error) = await _api.GeneratePracticeQuestionsAsync(jobId, ct);
        return kit is null ? BadRequest(new { message = error }) : Ok(kit);
    }

    [HttpPost]
    public async Task<IActionResult> CoachFeedback([FromBody] InterviewFeedbackRequestDto dto, CancellationToken ct)
    {
        var (feedback, error) = await _api.GetInterviewFeedbackAsync(dto, ct);
        return feedback is null ? BadRequest(new { message = error }) : Ok(feedback);
    }

    /// <summary>Downloads the RFC 5545 .ics calendar invite for the candidate's own scheduled interview.</summary>
    [HttpGet]
    public async Task<IActionResult> InterviewIcs(Guid id, CancellationToken ct)
    {
        var file = await _api.DownloadInterviewIcsAsync(id, ct);
        return file is null
            ? NotFound()
            : File(file.Value.Bytes, "text/calendar; charset=utf-8", file.Value.FileName);
    }

    /// <summary>Secure download or inline PDF preview proxy for the candidate's own uploaded resume.</summary>
    [HttpGet]
    public async Task<IActionResult> Resume(Guid id, bool inline = false, CancellationToken ct = default)
    {
        var file = await _api.DownloadResumeAsync(id, inline, ct);
        if (file is null)
        {
            return NotFound();
        }

        if (inline)
        {
            Response.Headers.ContentDisposition = $"inline; filename=\"{file.Value.FileName}\"";
            return File(file.Value.Stream, file.Value.ContentType);
        }

        return File(file.Value.Stream, file.Value.ContentType, file.Value.FileName);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ActivateResume(Guid id, string? returnTo = null, CancellationToken ct = default)
    {
        var ok = await _api.ActivateResumeAsync(id, ct);
        TempData[ok ? "Message" : "Error"] = ok ? "Active resume updated." : "Could not activate resume.";
        return string.Equals(returnTo, "resume", StringComparison.OrdinalIgnoreCase)
            ? RedirectToAction("Index", "Resume")
            : RedirectToAction(nameof(Profile));
    }

    [HttpPost]
    public async Task<IActionResult> ToggleSaveJob(Guid jobId, bool save, CancellationToken ct)
    {
        var (ok, error) = await _api.ToggleSaveJobAsync(jobId, save, ct);
        return ok ? Ok(new { jobId, isSaved = save }) : BadRequest(new { message = error });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword(string currentPassword, string newPassword, string confirmPassword, CancellationToken ct)
    {
        if (newPassword != confirmPassword)
        {
            TempData["Error"] = "New password and confirmation do not match.";
            return RedirectToAction(nameof(Profile));
        }

        var (ok, error) = await _api.ChangePasswordAsync(new ChangePasswordRequestDto(currentPassword, newPassword), ct);
        TempData[ok ? "Message" : "Error"] = ok ? "Password updated successfully." : error ?? "Could not change password.";
        return RedirectToAction(nameof(Profile));
    }

    [HttpGet]
    public async Task<IActionResult> ExportData(CancellationToken ct)
    {
        var bytes = await _api.ExportMyDataAsync(ct);
        if (bytes is null)
        {
            TempData["Error"] = "Could not export your data.";
            return RedirectToAction(nameof(Profile));
        }

        return File(bytes, "application/json", "my-recruitment-data.json");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteProfile(CancellationToken ct)
    {
        var (ok, error) = await _api.DeleteMyProfileAsync(ct);
        TempData[ok ? "Message" : "Error"] = ok
            ? "Your profile, resumes, applications, and saved jobs have been deleted."
            : error ?? "Could not delete profile.";
        return RedirectToAction(nameof(Profile));
    }
}
