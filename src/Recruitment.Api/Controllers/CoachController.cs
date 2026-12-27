using Recruitment.Api.Auth;
using Recruitment.Api.Services;
using Recruitment.Application.Abstractions.AI;
using Recruitment.Application.Abstractions.Persistence;
using Recruitment.Application.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Recruitment.Api.Controllers;

/// <summary>AI Career Coach APIs — ATS resume tips, skill-gap roadmap, and mock interview practice.</summary>
[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = RecruitmentPolicies.CandidatePortal)]
[EnableRateLimiting("ai")]
public class CoachController : ControllerBase
{
    private readonly ICareerCoachService _coach;
    private readonly ITalentRepository _repository;
    private readonly IUserStore _users;
    private readonly ICurrentUser _currentUser;

    public CoachController(
        ICareerCoachService coach,
        ITalentRepository repository,
        IUserStore users,
        ICurrentUser currentUser)
    {
        _coach = coach;
        _repository = repository;
        _users = users;
        _currentUser = currentUser;
    }

    /// <summary>Generate ATS readiness score, missing keywords, bullet rewrites, and learning roadmap for a target job.</summary>
    [HttpPost("resume-tips/{jobId:guid}")]
    public async Task<ActionResult<ResumeTipsResultDto>> GetResumeTips(Guid jobId, CancellationToken ct)
    {
        var (candidate, job, error) = await ResolveAsync(jobId, ct);
        if (error is not null) return error;

        var latestResume = await _repository.GetLatestResumeForCandidateAsync(candidate!.Id, ct);
        var result = await _coach.AnalyzeResumeForRoleAsync(candidate, job!, latestResume?.RawText, ct);
        return Ok(result);
    }

    /// <summary>Generate role-specific mock interview practice questions for the signed-in candidate.</summary>
    [HttpPost("interview-questions/{jobId:guid}")]
    public async Task<ActionResult<InterviewKitDto>> GeneratePracticeQuestions(Guid jobId, CancellationToken ct)
    {
        var (candidate, job, error) = await ResolveAsync(jobId, ct);
        if (error is not null) return error;

        var kit = await _coach.GeneratePracticeQuestionsAsync(candidate!, job!, ct);
        return Ok(kit);
    }

    /// <summary>Evaluate a candidate's typed practice answer and return instant AI feedback.</summary>
    [HttpPost("interview-feedback")]
    public async Task<ActionResult<InterviewFeedbackResultDto>> EvaluateAnswer([FromBody] InterviewFeedbackRequestDto request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Question) || string.IsNullOrWhiteSpace(request.Answer))
        {
            return BadRequest(new { message = "Both question and answer are required." });
        }

        var job = await _repository.GetJobDescriptionAsync(request.JobDescriptionId, ct);
        if (job is null)
        {
            return NotFound(new { message = $"Job description {request.JobDescriptionId} was not found." });
        }

        var feedback = await _coach.EvaluateAnswerAsync(job, request.Question, request.Answer, ct);
        return Ok(feedback);
    }

    private async Task<(Domain.Entities.Candidate? Candidate, Domain.Entities.JobDescription? Job, ActionResult? Error)> ResolveAsync(Guid jobId, CancellationToken ct)
    {
        var user = await _users.FindAsync(_currentUser.Username, ct);
        if (user?.CandidateId is not { } candidateId)
        {
            return (null, null, BadRequest(new { message = "Upload your resume or complete your profile first." }));
        }

        var candidate = await _repository.GetCandidateAsync(candidateId, ct);
        if (candidate is null)
        {
            return (null, null, BadRequest(new { message = "Candidate profile not found." }));
        }

        var job = await _repository.GetJobDescriptionAsync(jobId, ct);
        if (job is null)
        {
            return (null, null, NotFound(new { message = $"Job description {jobId} was not found." }));
        }

        return (candidate, job, null);
    }
}
