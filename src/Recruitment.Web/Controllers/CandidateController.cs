using Recruitment.Application.DTOs;
using Recruitment.Web.Auth;
using Recruitment.Web.Models;
using Recruitment.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Recruitment.Web.Controllers;

/// <summary>Candidate Dashboard (recruiter portal — lists all candidates with detail drawer).</summary>
[Authorize(Roles = WebRoles.RecruiterPortal)]
public class CandidateController : Controller
{
    private readonly RecruitmentApiClient _api;

    public CandidateController(RecruitmentApiClient api) => _api = api;

    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var vm = new CandidateListViewModel();
        try
        {
            vm.Candidates = await _api.GetCandidatesAsync(ct);
            vm.Jobs = await _api.GetJobDescriptionsAsync(includeClosed: false, ct);
            vm.Reviews = await _api.GetAllRecruiterReviewsAsync(ct);
        }
        catch (HttpRequestException ex)
        {
            TempData["Error"] = $"Backend API unreachable: {ex.Message}. Start the Recruitment.Api project.";
        }

        return View(vm);
    }

    /// <summary>AJAX natural-language semantic talent search proxy.</summary>
    [HttpGet]
    public async Task<IActionResult> Search(string? q, int topK = 10, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(q))
        {
            return Ok(Array.Empty<CandidateSearchHitDto>());
        }

        var hits = await _api.SearchCandidatesAsync(q, topK, ct);
        return Ok(hits);
    }

    /// <summary>AJAX fetch of a single candidate's private recruiter review.</summary>
    [HttpGet]
    public async Task<IActionResult> Review(Guid id, CancellationToken ct = default)
    {
        var review = await _api.GetRecruiterReviewAsync(id, ct);
        return review is null ? NotFound() : Ok(review);
    }

    /// <summary>AJAX save of a candidate's recruiter-only star rating and custom tags.</summary>
    [HttpPut]
    public async Task<IActionResult> SaveReview(Guid id, [FromBody] UpdateRecruiterReviewRequestDto dto, CancellationToken ct = default)
    {
        var (review, error) = await _api.UpdateRecruiterReviewAsync(id, dto, ct);
        return review is null ? BadRequest(new { message = error ?? "Could not save review." }) : Ok(review);
    }

    /// <summary>AJAX append of a private recruiter note.</summary>
    [HttpPost]
    public async Task<IActionResult> AddNote(Guid id, [FromBody] AddRecruiterNoteRequestDto dto, CancellationToken ct = default)
    {
        var (review, error) = await _api.AddRecruiterNoteAsync(id, dto.Content, ct);
        return review is null ? BadRequest(new { message = error ?? "Could not add note." }) : Ok(review);
    }

    /// <summary>AJAX delete of a private recruiter note.</summary>
    [HttpDelete]
    public async Task<IActionResult> DeleteNote(Guid id, Guid noteId, CancellationToken ct = default)
    {
        var (review, error) = await _api.DeleteRecruiterNoteAsync(id, noteId, ct);
        return review is null ? BadRequest(new { message = error ?? "Could not delete note." }) : Ok(review);
    }

    /// <summary>Secure download or inline-preview proxy for any candidate's stored resume (recruiters only).</summary>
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
            var safeName = Path.GetFileName(file.Value.FileName);
            Response.Headers.ContentDisposition = $"inline; filename=\"{safeName}\"";
            return File(file.Value.Stream, file.Value.ContentType);
        }

        return File(file.Value.Stream, file.Value.ContentType, file.Value.FileName);
    }
}
