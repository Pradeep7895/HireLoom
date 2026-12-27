using Recruitment.Api.Auth;
using Recruitment.Api.Services;
using Recruitment.Application.Abstractions.Persistence;
using Recruitment.Application.Common;
using Recruitment.Application.DTOs;
using Recruitment.Application.Features.Evaluation;
using Recruitment.Application.Mapping;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Recruitment.Api.Controllers;

/// <summary>
/// Matching APIs — trigger the full AI evaluation workflow
/// (Extract → Analyze → Match → Generate Questions → Rank) and read back evaluations.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = RecruitmentPolicies.Recruiters)]
public class MatchingController : ControllerBase
{
    private readonly ICommandHandler<EvaluateCandidatesCommand, RecruitmentEvaluationResultDto> _evaluate;
    private readonly ITalentRepository _repository;
    private readonly ICurrentUser _currentUser;

    public MatchingController(
        ICommandHandler<EvaluateCandidatesCommand, RecruitmentEvaluationResultDto> evaluate,
        ITalentRepository repository,
        ICurrentUser currentUser)
    {
        _evaluate = evaluate;
        _repository = repository;
        _currentUser = currentUser;
    }

    /// <summary>Runs the orchestrated multi-agent evaluation for a job description.</summary>
    [HttpPost("evaluate")]
    [EnableRateLimiting("ai")]
    public async Task<ActionResult<RecruitmentEvaluationResultDto>> Evaluate(
        [FromBody] EvaluateCandidatesRequestDto request,
        CancellationToken ct)
    {
        var result = await _evaluate.HandleAsync(new EvaluateCandidatesCommand(request, _currentUser.Name), ct);
        return Ok(result);
    }

    /// <summary>Returns the stored evaluations for a job.</summary>
    [HttpGet("job/{jobId:guid}/evaluations")]
    public async Task<ActionResult<IEnumerable<CandidateEvaluationDto>>> GetEvaluations(Guid jobId, CancellationToken ct)
    {
        var evaluations = await _repository.GetEvaluationsForJobAsync(jobId, ct);
        return Ok(evaluations.Select(e => e.ToDto()));
    }

    /// <summary>Returns all stored evaluations across jobs (used by recruiter dashboard analytics).</summary>
    [HttpGet("evaluations")]
    public async Task<ActionResult<IEnumerable<CandidateEvaluationDto>>> GetAllEvaluations(CancellationToken ct)
    {
        var evaluations = await _repository.ListAllEvaluationsAsync(ct);
        return Ok(evaluations.Select(e => e.ToDto()));
    }
}
