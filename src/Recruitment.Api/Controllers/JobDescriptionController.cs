using Recruitment.Api.Auth;
using Recruitment.Api.Services;
using Recruitment.Application.Abstractions.Persistence;
using Recruitment.Application.Common;
using Recruitment.Application.DTOs;
using Recruitment.Application.Features.JobDescriptions;
using Recruitment.Application.Mapping;
using Recruitment.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Recruitment.Api.Controllers;

/// <summary>Job Description APIs — register and list roles to match candidates against.</summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
public class JobDescriptionController : ControllerBase
{
    private readonly ICommandHandler<CreateJobDescriptionCommand, JobDescriptionDto> _create;
    private readonly IQueryHandler<ListJobDescriptionsQuery, IReadOnlyList<JobDescriptionDto>> _list;
    private readonly ITalentRepository _repository;
    private readonly JobDescriptionService _service;
    private readonly IJobDescriptionGenerator _generator;
    private readonly IUserStore _users;
    private readonly ICurrentUser _currentUser;

    public JobDescriptionController(
        ICommandHandler<CreateJobDescriptionCommand, JobDescriptionDto> create,
        IQueryHandler<ListJobDescriptionsQuery, IReadOnlyList<JobDescriptionDto>> list,
        ITalentRepository repository,
        JobDescriptionService service,
        IJobDescriptionGenerator generator,
        IUserStore users,
        ICurrentUser currentUser)
    {
        _create = create;
        _list = list;
        _repository = repository;
        _service = service;
        _generator = generator;
        _users = users;
        _currentUser = currentUser;
    }

    /// <summary>Register a new job description (recruiter portal).</summary>
    [HttpPost]
    [Authorize(Policy = RecruitmentPolicies.Recruiters)]
    public async Task<ActionResult<JobDescriptionDto>> Create([FromBody] CreateJobDescriptionDto dto, CancellationToken ct)
    {
        var result = await _create.HandleAsync(new CreateJobDescriptionCommand(dto, _currentUser.Name), ct);
        return CreatedAtAction(nameof(GetAll), new { id = result.Id }, result);
    }

    /// <summary>List roles. Candidates see open roles only; recruiters may pass includeClosed=true.</summary>
    [HttpGet]
    [Authorize(Policy = RecruitmentPolicies.CandidatePortal)]
    public async Task<ActionResult<IReadOnlyList<JobDescriptionDto>>> GetAll([FromQuery] bool includeClosed = false, CancellationToken ct = default)
    {
        var all = await _list.HandleAsync(new ListJobDescriptionsQuery(), ct);
        var isRecruiter = RecruitmentRoles.RecruiterRoles.Any(r => _currentUser.IsInRole(r));
        if (includeClosed && isRecruiter)
        {
            return Ok(all);
        }

        return Ok(all.Where(j => j.IsOpen).ToList());
    }

    /// <summary>Fetch a single job description (recruiter edit view).</summary>
    [HttpGet("{id:guid}")]
    [Authorize(Policy = RecruitmentPolicies.Recruiters)]
    public async Task<ActionResult<JobDescriptionDto>> GetById(Guid id, CancellationToken ct)
    {
        var job = await _repository.GetJobDescriptionAsync(id, ct);
        return job is null ? NotFound(new { message = $"Job description {id} was not found." }) : Ok(job.ToDto());
    }

    /// <summary>Live recruiter statistics per JD: applicant count, saved count, and ranking status.</summary>
    [HttpGet("stats")]
    [Authorize(Policy = RecruitmentPolicies.Recruiters)]
    public async Task<ActionResult<IReadOnlyList<JobDescriptionStatsDto>>> GetStats(CancellationToken ct)
    {
        var jobs = await _repository.ListJobDescriptionsAsync(ct);
        var apps = await _repository.ListApplicationsAsync(null, ct);
        var savedCounts = await _repository.GetAllSavedJobCountsAsync(ct);
        var rankings = (await _repository.ListAllRankingsAsync(ct)).ToDictionary(r => r.JobDescriptionId);

        var appCounts = apps.GroupBy(a => a.JobDescriptionId).ToDictionary(g => g.Key, g => g.Count());
        var stats = jobs.Select(j =>
        {
            var ranked = rankings.TryGetValue(j.Id, out var r) && r.Candidates.Count > 0;
            double? topScore = ranked ? r!.Candidates.Max(c => c.Score.Value) : null;
            return new JobDescriptionStatsDto(
                j.Id,
                appCounts.GetValueOrDefault(j.Id),
                savedCounts.GetValueOrDefault(j.Id),
                ranked,
                topScore);
        }).ToList();

        return Ok(stats);
    }

    /// <summary>Update an existing job description and refresh its RAG embedding.</summary>
    [HttpPut("{id:guid}")]
    [Authorize(Policy = RecruitmentPolicies.Recruiters)]
    public async Task<ActionResult<JobDescriptionDto>> Update(Guid id, [FromBody] UpdateJobDescriptionDto dto, CancellationToken ct)
    {
        var updated = await _service.UpdateAsync(id, dto, _currentUser.Name, ct);
        return Ok(updated);
    }

    /// <summary>Open or close a job description (closed jobs are hidden from candidates).</summary>
    [HttpPatch("{id:guid}/status")]
    [Authorize(Policy = RecruitmentPolicies.Recruiters)]
    public async Task<ActionResult<JobDescriptionDto>> SetStatus(Guid id, [FromBody] SetJobStatusRequestDto request, CancellationToken ct)
    {
        var updated = await _service.SetOpenAsync(id, request.IsOpen, _currentUser.Name, ct);
        return Ok(updated);
    }

    /// <summary>Delete a job description, its vector embedding, and related job records.</summary>
    [HttpDelete("{id:guid}")]
    [Authorize(Policy = RecruitmentPolicies.Recruiters)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await _service.DeleteAsync(id, _currentUser.Name, ct);
        return Ok(new { id, deleted = true });
    }

    /// <summary>Generate a structured Job Description draft from a short prompt using Groq LLM (with fallback).</summary>
    [HttpPost("generate")]
    [Authorize(Policy = RecruitmentPolicies.Recruiters)]
    [EnableRateLimiting("ai")]
    public async Task<ActionResult<GenerateJobDescriptionResponseDto>> Generate([FromBody] GenerateJobDescriptionRequestDto request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Prompt))
        {
            return BadRequest(new { message = "Please enter a brief role description prompt." });
        }

        return Ok(await _generator.GenerateAsync(request.Prompt, ct));
    }

    /// <summary>
    /// Returns open roles enriched with deterministic skill-overlap match scores
    /// for the signed-in candidate's parsed profile.
    /// </summary>
    [HttpGet("matches")]
    [Authorize(Policy = RecruitmentPolicies.CandidatePortal)]
    public async Task<ActionResult<IReadOnlyList<JobMatchPreviewDto>>> GetMatches(CancellationToken ct)
    {
        var jobs = (await _repository.ListJobDescriptionsAsync(ct)).Where(j => j.IsOpen).ToList();
        var user = await _users.FindAsync(_currentUser.Username, ct);
        var candidate = user?.CandidateId is { } candidateId
            ? await _repository.GetCandidateAsync(candidateId, ct)
            : null;

        var applications = candidate is not null
            ? (await _repository.ListApplicationsForCandidateAsync(candidate.Id, ct))
                .ToDictionary(a => a.JobDescriptionId)
            : new Dictionary<Guid, Domain.Entities.JobApplication>();

        var savedIds = candidate is not null
            ? (await _repository.ListSavedJobIdsAsync(candidate.Id, ct)).ToHashSet()
            : new HashSet<Guid>();

        var matches = jobs.Select(j => j.ToMatchPreview(candidate, applications.GetValueOrDefault(j.Id), savedIds.Contains(j.Id)));
        if (candidate is not null)
        {
            matches = matches.OrderByDescending(m => m.FitScore ?? 0);
        }

        return Ok(matches.ToList());
    }

    /// <summary>Bookmark/save an open role for the signed-in candidate.</summary>
    [HttpPost("{jobId:guid}/save")]
    [Authorize(Policy = RecruitmentPolicies.CandidatePortal)]
    public async Task<IActionResult> SaveJob(Guid jobId, CancellationToken ct)
    {
        var user = await _users.FindAsync(_currentUser.Username, ct);
        if (user?.CandidateId is not { } candidateId)
        {
            return BadRequest(new { message = "Create your profile or upload a resume before saving jobs." });
        }

        var job = await _repository.GetJobDescriptionAsync(jobId, ct);
        if (job is null)
        {
            return NotFound(new { message = $"Job description {jobId} was not found." });
        }

        await _repository.SaveJobAsync(candidateId, jobId, ct);
        return Ok(new { jobId, isSaved = true });
    }

    /// <summary>Remove a saved/bookmarked role for the signed-in candidate.</summary>
    [HttpDelete("{jobId:guid}/save")]
    [Authorize(Policy = RecruitmentPolicies.CandidatePortal)]
    public async Task<IActionResult> UnsaveJob(Guid jobId, CancellationToken ct)
    {
        var user = await _users.FindAsync(_currentUser.Username, ct);
        if (user?.CandidateId is not { } candidateId)
        {
            return BadRequest(new { message = "Candidate profile not found." });
        }

        await _repository.UnsaveJobAsync(candidateId, jobId, ct);
        return Ok(new { jobId, isSaved = false });
    }
}
