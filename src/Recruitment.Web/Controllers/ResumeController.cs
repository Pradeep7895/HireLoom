using Recruitment.Application.DTOs;
using Recruitment.Web.Auth;
using Recruitment.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Recruitment.Web.Controllers;

/// <summary>
/// Resume Upload Portal with drag-and-drop live stage progress and version history for candidates.
/// </summary>
[Authorize]
public class ResumeController : Controller
{
    private readonly RecruitmentApiClient _api;

    public ResumeController(RecruitmentApiClient api) => _api = api;

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var isCandidate = IsCandidateOnly();
        ViewBag.IsCandidate = isCandidate;
        if (isCandidate)
        {
            try
            {
                ViewBag.Versions = await _api.GetMyResumesAsync(ct);
            }
            catch
            {
                ViewBag.Versions = Array.Empty<ResumeVersionDto>();
            }
        }
        else
        {
            ViewBag.Versions = Array.Empty<ResumeVersionDto>();
        }

        return View();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Upload(List<IFormFile> files, CancellationToken ct)
    {
        var isCandidate = IsCandidateOnly();
        if (files is null || files.Count == 0)
        {
            TempData["Error"] = "Please select at least one resume file.";
            return RedirectToAction(nameof(Index));
        }

        var toProcess = isCandidate ? files.Where(f => f.Length > 0).Take(1) : files.Where(f => f.Length > 0);
        var uploaded = 0;
        foreach (var file in toProcess)
        {
            await using var stream = file.OpenReadStream();
            var (result, error) = await _api.UploadResumeWithResultAsync(stream, file.FileName, ct);
            if (result is null)
            {
                TempData["Error"] = error ?? $"Failed to process {file.FileName}.";
                return RedirectToAction(nameof(Index));
            }

            uploaded++;
        }

        if (isCandidate)
        {
            TempData["Message"] = "Your resume was processed and added to your version history.";
            return RedirectToAction("Profile", "Portal");
        }

        TempData["Message"] = $"Successfully processed {uploaded} resume(s).";
        return RedirectToAction("Index", "Candidate");
    }

    /// <summary>AJAX upload endpoint powering the animated live stage progress bar.</summary>
    [HttpPost]
    public async Task<IActionResult> UploadAjax(IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            return BadRequest(new { message = "Please select a resume file." });
        }

        await using var stream = file.OpenReadStream();
        var (result, error) = await _api.UploadResumeWithResultAsync(stream, file.FileName, ct);
        return result is null ? BadRequest(new { message = error ?? "Upload failed." }) : Ok(result);
    }

    /// <summary>Central Resume Library for recruiters — searchable table across all candidates.</summary>
    [HttpGet]
    [Authorize(Roles = WebRoles.RecruiterPortal)]
    public async Task<IActionResult> Library(string? q = null, string? status = null, CancellationToken ct = default)
    {
        var activeStatus = string.IsNullOrWhiteSpace(status) ? "All" : status;
        ViewBag.Query = q ?? string.Empty;
        ViewBag.Status = activeStatus;

        IReadOnlyList<ResumeLibraryItemDto> items = Array.Empty<ResumeLibraryItemDto>();
        try
        {
            items = await _api.ListAllResumesAsync(q, activeStatus, ct);
        }
        catch (HttpRequestException ex)
        {
            TempData["Error"] = $"Backend API unreachable: {ex.Message}.";
        }

        return View(items);
    }

    /// <summary>Re-runs Extract -> Parse -> Embed on an already stored resume.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = WebRoles.RecruiterPortal)]
    public async Task<IActionResult> Reprocess(Guid id, string? q = null, string? status = null, CancellationToken ct = default)
    {
        var (result, error) = await _api.ReprocessResumeAsync(id, ct);
        if (result is null)
        {
            TempData["Error"] = error ?? "Could not re-process resume.";
        }
        else
        {
            TempData["Message"] = $"Re-processed resume for {result.CandidateName} (status: {result.Status}).";
        }

        return RedirectToAction(nameof(Library), new { q, status });
    }

    private bool IsCandidateOnly() =>
        User.IsInRole(WebRoles.Candidate)
        && !(User.IsInRole(WebRoles.Recruiter) || User.IsInRole(WebRoles.Administrator));
}
