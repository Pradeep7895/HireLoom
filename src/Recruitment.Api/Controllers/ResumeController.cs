using Recruitment.Api.Auth;
using Recruitment.Api.Services;
using Recruitment.Application.Abstractions.Audit;
using Recruitment.Application.Abstractions.Persistence;
using Recruitment.Application.Abstractions.Storage;
using Recruitment.Application.DTOs;
using Recruitment.Application.Mapping;
using Recruitment.Application.Services;
using Recruitment.Domain.Entities;
using Recruitment.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Recruitment.Api.Controllers;

/// <summary>Resume APIs — upload (single &amp; bulk), version history, activate, preview &amp; download.</summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
public class ResumeController : ControllerBase
{
    private readonly ResumeProcessingService _processing;
    private readonly ITalentRepository _repository;
    private readonly IBlobStorage _blobStorage;
    private readonly IAuditLogger _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IUserStore _users;

    public ResumeController(
        ResumeProcessingService processing,
        ITalentRepository repository,
        IBlobStorage blobStorage,
        IAuditLogger audit,
        ICurrentUser currentUser,
        IUserStore users)
    {
        _processing = processing;
        _repository = repository;
        _blobStorage = blobStorage;
        _audit = audit;
        _currentUser = currentUser;
        _users = users;
    }

    /// <summary>
    /// Upload and process a single resume. For candidates who already have a profile,
    /// updates the existing candidate record instead of creating a duplicate, and stores
    /// the file as the new active resume version.
    /// </summary>
    [HttpPost("upload")]
    [Authorize(Policy = RecruitmentPolicies.CandidatePortal)]
    [RequestSizeLimit(20_000_000)]
    public async Task<ActionResult<ResumeUploadResultDto>> Upload(IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            return BadRequest(new { message = "A non-empty resume file is required." });
        }

        Guid? existingCandidateId = null;
        var isCandidateOnly = _currentUser.IsInRole(RecruitmentRoles.Candidate)
                              && !RecruitmentRoles.RecruiterRoles.Any(r => _currentUser.IsInRole(r));
        if (isCandidateOnly)
        {
            existingCandidateId = (await _users.FindAsync(_currentUser.Username, ct))?.CandidateId;
        }

        await using var stream = file.OpenReadStream();
        var result = await _processing.ProcessAsync(stream, file.FileName, _currentUser.Name, ct, existingCandidateId);

        if (_currentUser.IsInRole(RecruitmentRoles.Candidate))
        {
            await _users.LinkCandidateAsync(_currentUser.Username, result.CandidateId, ct);
        }

        return Ok(result);
    }

    /// <summary>
    /// Central Resume Library for recruiters: lists all uploaded resumes across candidates with
    /// optional status filter (All / Active / Failed) and keyword search across file name,
    /// candidate name, and extracted raw text.
    /// </summary>
    [HttpGet]
    [Authorize(Policy = RecruitmentPolicies.Recruiters)]
    public async Task<ActionResult<IReadOnlyList<ResumeLibraryItemDto>>> ListAll(
        [FromQuery] string? q = null,
        [FromQuery] string? status = null,
        CancellationToken ct = default)
    {
        var resumes = await _repository.ListAllResumesAsync(ct);
        var candidates = (await _repository.ListCandidatesAsync(ct))
            .ToDictionary(c => c.Id, c => c.FullName);

        var query = q?.Trim();
        var statusFilter = status?.Trim();

        var items = new List<ResumeLibraryItemDto>();
        foreach (var r in resumes)
        {
            if (string.Equals(statusFilter, "Active", StringComparison.OrdinalIgnoreCase)
                && (!r.IsActive || r.Status == ResumeStatus.Failed))
            {
                continue;
            }

            if (string.Equals(statusFilter, "Failed", StringComparison.OrdinalIgnoreCase)
                && r.Status != ResumeStatus.Failed)
            {
                continue;
            }

            var candidateName = r.CandidateId is { } cid && candidates.TryGetValue(cid, out var name)
                ? name
                : null;

            string? snippet = null;
            if (!string.IsNullOrWhiteSpace(query))
            {
                var matchesFile = r.FileName.Contains(query, StringComparison.OrdinalIgnoreCase);
                var matchesCandidate = candidateName?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
                var matchesText = r.RawText?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
                if (!matchesFile && !matchesCandidate && !matchesText)
                {
                    continue;
                }

                if (matchesText)
                {
                    snippet = BuildSnippet(r.RawText, query);
                }
            }
            else if (!string.IsNullOrWhiteSpace(r.RawText))
            {
                var collapsed = CollapseWhitespace(r.RawText);
                snippet = collapsed.Length > 140 ? collapsed[..140] + "…" : collapsed;
            }

            items.Add(new ResumeLibraryItemDto(
                r.Id,
                r.CandidateId,
                candidateName,
                r.FileName,
                r.Status,
                r.IsActive,
                r.FailureReason,
                snippet,
                r.CreatedAtUtc));
        }

        return Ok(items);
    }

    /// <summary>Re-runs Extract -> Parse -> Embed on an already stored resume file.</summary>
    [HttpPost("{resumeId:guid}/reprocess")]
    [Authorize(Policy = RecruitmentPolicies.Recruiters)]
    public async Task<ActionResult<ResumeUploadResultDto>> Reprocess(Guid resumeId, CancellationToken ct)
    {
        var result = await _processing.ReprocessAsync(resumeId, _currentUser.Name, ct);
        return Ok(result);
    }

    /// <summary>List all resume versions uploaded for the signed-in candidate.</summary>
    [HttpGet("me")]
    [Authorize(Policy = RecruitmentPolicies.CandidatePortal)]
    public async Task<ActionResult<IReadOnlyList<ResumeVersionDto>>> ListMine(CancellationToken ct)
    {
        var candidateId = (await _users.FindAsync(_currentUser.Username, ct))?.CandidateId;
        if (candidateId is null)
        {
            return Ok(Array.Empty<ResumeVersionDto>());
        }

        var versions = await _repository.ListResumesForCandidateAsync(candidateId.Value, ct);
        return Ok(versions.Select(v => v.ToVersionDto()).ToList());
    }

    /// <summary>Mark one of the candidate's uploaded resume versions as the active resume.</summary>
    [HttpPut("{resumeId:guid}/activate")]
    [Authorize(Policy = RecruitmentPolicies.CandidatePortal)]
    public async Task<IActionResult> Activate(Guid resumeId, CancellationToken ct)
    {
        var resume = await _repository.GetResumeAsync(resumeId, ct);
        if (resume is null || resume.CandidateId is null)
        {
            return NotFound(new { message = $"Resume {resumeId} was not found." });
        }

        var isRecruiter = RecruitmentRoles.RecruiterRoles.Any(r => _currentUser.IsInRole(r));
        if (!isRecruiter)
        {
            var user = await _users.FindAsync(_currentUser.Username, ct);
            if (user?.CandidateId is null || resume.CandidateId != user.CandidateId)
            {
                return Forbid();
            }
        }

        await _repository.SetActiveResumeAsync(resume.CandidateId.Value, resumeId, ct);
        await _audit.LogAsync(new AuditEntry(_currentUser.Name, "ResumeActivated", nameof(Resume), resumeId.ToString(),
            $"Set '{resume.FileName}' as active resume."), ct);

        return Ok(new { resumeId, isActive = true });
    }

    /// <summary>Bulk resume upload — processes each resume and reports per-file results.</summary>
    [HttpPost("bulk-upload")]
    [Authorize(Policy = RecruitmentPolicies.Recruiters)]
    [RequestSizeLimit(200_000_000)]
    public async Task<ActionResult<IEnumerable<ResumeUploadResultDto>>> BulkUpload(
        [FromForm] IFormFileCollection files,
        CancellationToken ct)
    {
        if (files is null || files.Count == 0)
        {
            return BadRequest("At least one resume file is required.");
        }

        var results = new List<ResumeUploadResultDto>();
        foreach (var file in files)
        {
            await using var stream = file.OpenReadStream();
            results.Add(await _processing.ProcessAsync(stream, file.FileName, _currentUser.Name, ct));
        }

        return Ok(results);
    }

    /// <summary>
    /// Download or inline-preview a stored resume file. Allowed for recruiters/admins,
    /// or for the candidate who owns the linked profile.
    /// </summary>
    [HttpGet("{resumeId:guid}/download")]
    [Authorize(Policy = RecruitmentPolicies.CandidatePortal)]
    public async Task<IActionResult> Download(Guid resumeId, [FromQuery] bool inline = false, CancellationToken ct = default)
    {
        var resume = await _repository.GetResumeAsync(resumeId, ct);
        if (resume is null)
        {
            return NotFound(new { message = $"Resume {resumeId} was not found." });
        }

        var isRecruiter = RecruitmentRoles.RecruiterRoles.Any(r => _currentUser.IsInRole(r));
        if (!isRecruiter)
        {
            var user = await _users.FindAsync(_currentUser.Username, ct);
            if (user?.CandidateId is null || resume.CandidateId != user.CandidateId)
            {
                return Forbid();
            }
        }

        var stream = await _blobStorage.DownloadAsync(resume.BlobPath, ct);
        var contentType = GetContentType(resume.FileName);
        var safeFileName = Path.GetFileName(resume.FileName);

        if (inline)
        {
            Response.Headers.ContentDisposition = $"inline; filename=\"{safeFileName}\"";
            return File(stream, contentType);
        }

        return File(stream, contentType, safeFileName);
    }

    private static string GetContentType(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".txt" => "text/plain",
        ".md" => "text/markdown",
        ".json" => "application/json",
        ".csv" => "text/csv",
        _ => "application/octet-stream"
    };

    private static string CollapseWhitespace(string input) =>
        string.Join(' ', input.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string? BuildSnippet(string? text, string query)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var normalized = CollapseWhitespace(text);
        var idx = normalized.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            return normalized.Length > 140 ? normalized[..140] + "…" : normalized;
        }

        const int context = 65;
        var start = Math.Max(0, idx - context);
        var length = Math.Min(normalized.Length - start, query.Length + context * 2);
        var prefix = start > 0 ? "…" : string.Empty;
        var suffix = start + length < normalized.Length ? "…" : string.Empty;
        return $"{prefix}{normalized.Substring(start, length)}{suffix}";
    }
}
