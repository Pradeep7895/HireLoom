using Recruitment.Application.DTOs;
using Recruitment.Domain.Entities;

namespace Recruitment.Application.Abstractions.AI;

/// <summary>
/// AI Career Coach providing ATS resume optimization, missing keyword analysis,
/// skill-gap learning roadmaps, role-specific mock interview questions, and answer feedback.
/// </summary>
public interface ICareerCoachService
{
    Task<ResumeTipsResultDto> AnalyzeResumeForRoleAsync(
        Candidate candidate,
        JobDescription job,
        string? resumeText = null,
        CancellationToken ct = default);

    Task<InterviewKitDto> GeneratePracticeQuestionsAsync(
        Candidate candidate,
        JobDescription job,
        CancellationToken ct = default);

    Task<InterviewFeedbackResultDto> EvaluateAnswerAsync(
        JobDescription job,
        string question,
        string answer,
        CancellationToken ct = default);
}
