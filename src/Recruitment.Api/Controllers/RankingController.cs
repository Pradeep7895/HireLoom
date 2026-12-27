using System.Text;
using Recruitment.Api.Auth;
using Recruitment.Api.Services;
using Recruitment.Application.Abstractions.Audit;
using Recruitment.Application.Abstractions.Persistence;
using Recruitment.Application.Common;
using Recruitment.Application.DTOs;
using Recruitment.Application.Features.Evaluation;
using Recruitment.Application.Mapping;
using Recruitment.Domain.Entities;
using Recruitment.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Recruitment.Api.Controllers;

/// <summary>Ranking APIs — retrieve saved evaluations/shortlists, move top N to Shortlisted, and export CSV.</summary>
[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = RecruitmentPolicies.Recruiters)]
public class RankingController : ControllerBase
{
    private readonly IQueryHandler<GetRankingQuery, CandidateRankingDto?> _getRanking;
    private readonly ITalentRepository _repository;
    private readonly IAuditLogger _audit;
    private readonly ICurrentUser _currentUser;

    public RankingController(
        IQueryHandler<GetRankingQuery, CandidateRankingDto?> getRanking,
        ITalentRepository repository,
        IAuditLogger audit,
        ICurrentUser currentUser)
    {
        _getRanking = getRanking;
        _repository = repository;
        _audit = audit;
        _currentUser = currentUser;
    }

    [HttpGet("job/{jobId:guid}")]
    public async Task<ActionResult<CandidateRankingDto>> GetForJob(Guid jobId, CancellationToken ct)
    {
        var ranking = await _getRanking.HandleAsync(new GetRankingQuery(jobId), ct);
        return ranking is null ? NotFound() : Ok(ranking);
    }

    /// <summary>Returns the saved ranking, evaluations, and interview kits for a job (auto-load without re-running AI).</summary>
    [HttpGet("job/{jobId:guid}/bundle")]
    public async Task<ActionResult<SavedRankingBundleDto>> GetBundle(Guid jobId, CancellationToken ct)
    {
        var ranking = await _repository.GetRankingForJobAsync(jobId, ct);
        if (ranking is null)
        {
            return NotFound(new { message = "No saved ranking exists for this job yet." });
        }

        var evaluations = await _repository.GetEvaluationsForJobAsync(jobId, ct);
        var kits = await _repository.GetInterviewKitsForJobAsync(jobId, ct);

        return Ok(new SavedRankingBundleDto(
            ranking.ToDto(),
            evaluations.Select(e => e.ToDto()).ToList(),
            kits.Select(k => k.ToDto()).ToList()));
    }

    /// <summary>Moves the top N ranked candidates into Shortlisted applications for the job.</summary>
    [HttpPost("job/{jobId:guid}/shortlist")]
    public async Task<ActionResult<IReadOnlyList<JobApplicationDto>>> ShortlistTop(
        Guid jobId,
        [FromBody] ShortlistTopCandidatesRequestDto request,
        CancellationToken ct)
    {
        var ranking = await _repository.GetRankingForJobAsync(jobId, ct);
        if (ranking is null)
        {
            return NotFound(new { message = "Run an evaluation for this job before shortlisting." });
        }

        var topN = Math.Clamp(request.TopN, 1, 50);
        var topCandidates = ranking.Candidates.OrderBy(c => c.Rank).Take(topN).ToList();
        var updated = new List<JobApplicationDto>();

        foreach (var rc in topCandidates)
        {
            var existing = await _repository.GetApplicationByCandidateAndJobAsync(rc.CandidateId, jobId, ct);
            if (existing is not null)
            {
                existing.UpdateStatus(ApplicationStatus.Shortlisted, _currentUser.Name,
                    $"Shortlisted from AI ranking (#{rc.Rank}, score {rc.Score.Value:0.#}).");
                await _repository.UpdateApplicationAsync(existing, ct);
                updated.Add(existing.ToDto());
            }
            else
            {
                var created = new JobApplication(rc.CandidateId, rc.CandidateName, jobId, ranking.JobTitle, rc.Score.Value, _currentUser.Name);
                created.UpdateStatus(ApplicationStatus.Shortlisted, _currentUser.Name,
                    $"Shortlisted from AI ranking (#{rc.Rank}, score {rc.Score.Value:0.#}).");
                await _repository.AddApplicationAsync(created, ct);
                updated.Add(created.ToDto());
            }
        }

        await _audit.LogAsync(new AuditEntry(_currentUser.Name, "TopCandidatesShortlisted", nameof(CandidateRanking), jobId.ToString(),
            $"Shortlisted top {updated.Count} ranked candidate(s) for '{ranking.JobTitle}'."), ct);

        return Ok(updated);
    }

    /// <summary>Exports the saved candidate ranking shortlist for a job as RFC-4180 CSV.</summary>
    [HttpGet("job/{jobId:guid}/export")]
    public async Task<IActionResult> ExportCsv(Guid jobId, CancellationToken ct)
    {
        var ranking = await _repository.GetRankingForJobAsync(jobId, ct);
        if (ranking is null)
        {
            return NotFound(new { message = "No saved ranking exists for this job yet." });
        }

        var evals = (await _repository.GetEvaluationsForJobAsync(jobId, ct))
            .GroupBy(e => e.CandidateId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.CreatedAtUtc).First());

        var sb = new StringBuilder();
        sb.AppendLine("Rank,Candidate,Score,Recommendation,MatchedSkills,SkillGaps,Justification");
        foreach (var c in ranking.Candidates.OrderBy(x => x.Rank))
        {
            evals.TryGetValue(c.CandidateId, out var ev);
            var matched = ev is not null ? string.Join("; ", ev.MatchedSkills) : "";
            var gaps = ev is not null ? string.Join("; ", ev.SkillGaps.Select(g => g.SkillName)) : "";
            sb.AppendLine(string.Join(",",
                c.Rank,
                Csv(c.CandidateName),
                c.Score.Value.ToString("0.#"),
                Csv(c.Recommendation.ToString()),
                Csv(matched),
                Csv(gaps),
                Csv(c.Justification)));
        }

        var safeTitle = new string(ranking.JobTitle.Where(ch => char.IsLetterOrDigit(ch) || ch == '-' || ch == '_').ToArray());
        if (string.IsNullOrWhiteSpace(safeTitle)) safeTitle = "shortlist";
        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        return File(bytes, "text/csv", $"ranking-{safeTitle}.csv");
    }

    private static string Csv(string? value)
    {
        var v = (value ?? string.Empty).Replace("\"", "\"\"");
        return $"\"{v}\"";
    }
}
