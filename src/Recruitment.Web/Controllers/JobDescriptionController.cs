using Recruitment.Application.DTOs;
using Recruitment.Web.Auth;
using Recruitment.Web.Models;
using Recruitment.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Recruitment.Web.Controllers;

/// <summary>Job Description Management Screens (recruiter portal) — lifecycle, stats, and AI JD generator.</summary>
[Authorize(Roles = WebRoles.RecruiterPortal)]
public class JobDescriptionController : Controller
{
    private readonly RecruitmentApiClient _api;

    public JobDescriptionController(RecruitmentApiClient api) => _api = api;

    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var vm = new JobDescriptionListViewModel();
        try
        {
            vm.Jobs = await _api.GetJobDescriptionsAsync(includeClosed: true, ct);
            var stats = await _api.GetJobDescriptionStatsAsync(ct);
            vm.Stats = stats.ToDictionary(s => s.JobId);
        }
        catch (HttpRequestException ex)
        {
            TempData["Error"] = $"Backend API unreachable: {ex.Message}. Start the Recruitment.Api project.";
        }

        return View(vm);
    }

    [HttpGet]
    public IActionResult Create() => View();

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(
        string title,
        string? department,
        string rawText,
        double minYearsExperience,
        string? requiredSkills,
        string? preferredSkills,
        CancellationToken ct)
    {
        var dto = new CreateJobDescriptionDto
        {
            Title = title,
            Department = department,
            RawText = rawText,
            MinYearsExperience = minYearsExperience,
            RequiredSkills = SplitSkills(requiredSkills),
            PreferredSkills = SplitSkills(preferredSkills)
        };

        await _api.CreateJobDescriptionAsync(dto, ct);
        TempData["Message"] = $"Job description '{title}' created.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        var job = await _api.GetJobDescriptionAsync(id, ct);
        if (job is null)
        {
            TempData["Error"] = "Job description not found.";
            return RedirectToAction(nameof(Index));
        }

        return View(job);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(
        Guid id,
        string title,
        string? department,
        string rawText,
        double minYearsExperience,
        string? requiredSkills,
        string? preferredSkills,
        CancellationToken ct)
    {
        var dto = new UpdateJobDescriptionDto
        {
            Title = title,
            Department = department,
            RawText = rawText,
            MinYearsExperience = minYearsExperience,
            RequiredSkills = SplitSkills(requiredSkills),
            PreferredSkills = SplitSkills(preferredSkills)
        };

        var (updated, error) = await _api.UpdateJobDescriptionAsync(id, dto, ct);
        TempData[updated is not null ? "Message" : "Error"] = updated is not null
            ? $"Job description '{updated.Title}' updated."
            : error ?? "Could not update job description.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetStatus(Guid id, bool isOpen, CancellationToken ct)
    {
        var (updated, error) = await _api.SetJobStatusAsync(id, isOpen, ct);
        TempData[updated is not null ? "Message" : "Error"] = updated is not null
            ? $"Job '{updated.Title}' marked as {(updated.IsOpen ? "Open" : "Closed")}."
            : error ?? "Could not change job status.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var (ok, error) = await _api.DeleteJobDescriptionAsync(id, ct);
        TempData[ok ? "Message" : "Error"] = ok
            ? "Job description deleted."
            : error ?? "Could not delete job description.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>AJAX proxy for the AI JD Generator powered by Groq LLM (with fallback).</summary>
    [HttpPost]
    public async Task<IActionResult> Generate([FromBody] GenerateJobDescriptionRequestDto request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request?.Prompt))
        {
            return BadRequest(new { message = "Please describe the role briefly." });
        }

        var (draft, error) = await _api.GenerateJobDescriptionAsync(request.Prompt, ct);
        return draft is null ? BadRequest(new { message = error ?? "Generation failed." }) : Ok(draft);
    }

    private static List<string> SplitSkills(string? csv) =>
        string.IsNullOrWhiteSpace(csv)
            ? new List<string>()
            : csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
}
