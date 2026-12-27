using Recruitment.Application.DTOs;
using Recruitment.Web.Auth;
using Recruitment.Web.Models;
using Recruitment.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Recruitment.Web.Controllers;

/// <summary>Ranking Dashboard — auto-loads saved results, runs AI evaluation, shortlists top N, and exports CSV.</summary>
[Authorize(Roles = WebRoles.RecruiterPortal)]
public class RankingController : Controller
{
    private readonly RecruitmentApiClient _api;

    public RankingController(RecruitmentApiClient api) => _api = api;

    public async Task<IActionResult> Index(Guid? jobId = null, CancellationToken ct = default)
    {
        var vm = new RankingViewModel { SelectedJobId = jobId };
        try
        {
            vm.Jobs = await _api.GetJobDescriptionsAsync(includeClosed: true, ct);
            if (jobId is { } id)
            {
                var saved = await _api.GetRankingBundleAsync(id, ct);
                if (saved is not null)
                {
                    vm.LoadedFromSaved = true;
                    vm.Result = new RecruitmentEvaluationResultDto
                    {
                        Ranking = saved.Ranking,
                        Evaluations = saved.Evaluations,
                        InterviewKits = saved.InterviewKits
                    };
                }
            }
        }
        catch (HttpRequestException ex)
        {
            TempData["Error"] = $"Backend API unreachable: {ex.Message}. Start the Recruitment.Api project.";
        }

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Evaluate(Guid jobId, int shortlistSize, bool appliedOnly = false, CancellationToken ct = default)
    {
        var request = new EvaluateCandidatesRequestDto
        {
            JobDescriptionId = jobId,
            InterviewShortlistSize = shortlistSize <= 0 ? 5 : shortlistSize,
            AppliedOnly = appliedOnly
        };

        var result = await _api.EvaluateAsync(request, ct);
        var vm = new RankingViewModel
        {
            Jobs = await _api.GetJobDescriptionsAsync(includeClosed: true, ct),
            SelectedJobId = jobId,
            AppliedOnly = appliedOnly,
            Result = result
        };

        return View("Index", vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ShortlistTop(Guid jobId, int topN = 3, CancellationToken ct = default)
    {
        var (apps, error) = await _api.ShortlistTopCandidatesAsync(jobId, topN, ct);
        TempData[apps is not null ? "Message" : "Error"] = apps is not null
            ? $"Moved top {apps.Count} ranked candidate(s) to Shortlisted in the Application Pipeline."
            : error ?? "Could not shortlist candidates.";
        return RedirectToAction(nameof(Index), new { jobId });
    }

    [HttpGet]
    public async Task<IActionResult> ExportCsv(Guid jobId, CancellationToken ct = default)
    {
        var file = await _api.ExportRankingCsvAsync(jobId, ct);
        if (file is null)
        {
            TempData["Error"] = "No saved ranking found to export.";
            return RedirectToAction(nameof(Index), new { jobId });
        }

        return File(file.Value.Bytes, "text/csv", file.Value.FileName);
    }
}
