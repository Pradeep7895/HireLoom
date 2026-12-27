using System.Text;
using Microsoft.Extensions.Logging;
using Recruitment.Application.Abstractions.Agents;
using Recruitment.Application.Abstractions.AI;
using Recruitment.Application.DTOs;
using Recruitment.Application.Mapping;
using Recruitment.Domain.Entities;
using Recruitment.Domain.Rules;
using Recruitment.Infrastructure.Agents;

namespace Recruitment.Infrastructure.AI;

/// <summary>
/// Groq/LLM-backed AI Career Coach with deterministic fallbacks for offline reliability.
/// </summary>
public class CareerCoachService : ICareerCoachService
{
    private const string ResumeTipsSystemPrompt =
        "You are an expert career coach and ATS resume optimizer. " +
        "Compare the candidate profile against the target job description and respond ONLY with JSON matching: " +
        "{\"atsReadinessScore\":number,\"summary\":string,\"missingKeywords\":[string]," +
        "\"bulletRewrites\":[{\"original\":string,\"improved\":string,\"reason\":string}]," +
        "\"skillGapRoadmap\":[{\"skill\":string,\"priority\":\"High|Medium|Low\",\"actionSteps\":[string],\"estimatedHours\":number}]}. " +
        "Keep arrays concise (max 4 bulletRewrites, max 5 roadmap items).";

    private const string FeedbackSystemPrompt =
        "You are a constructive technical interview coach. Evaluate the candidate's answer to the interview question " +
        "for the given role. Respond ONLY with JSON matching: " +
        "{\"score\":number,\"strengths\":[string],\"improvements\":[string],\"modelAnswerHint\":string}. " +
        "Score is an integer from 1 to 10. Be specific, encouraging, and concise.";

    private readonly ITextGenerationService _textGeneration;
    private readonly IInterviewAgent _interviewAgent;
    private readonly ILogger<CareerCoachService> _logger;

    public CareerCoachService(
        ITextGenerationService textGeneration,
        IInterviewAgent interviewAgent,
        ILogger<CareerCoachService> logger)
    {
        _textGeneration = textGeneration;
        _interviewAgent = interviewAgent;
        _logger = logger;
    }

    public async Task<ResumeTipsResultDto> AnalyzeResumeForRoleAsync(
        Candidate candidate,
        JobDescription job,
        string? resumeText = null,
        CancellationToken ct = default)
    {
        var fitScore = SkillMatchingRules.CalculateFitScore(candidate, job);
        var gaps = SkillMatchingRules.FindSkillGaps(candidate, job);
        var missingKeywords = gaps.Select(g => g.SkillName).ToList();

        if (_textGeneration.IsLive)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine($"TARGET ROLE: {job.Title}");
                sb.AppendLine($"DEPARTMENT: {job.Department}");
                sb.AppendLine($"REQUIRED SKILLS: {string.Join(", ", job.RequiredSkills.Select(s => s.Name))}");
                sb.AppendLine($"PREFERRED SKILLS: {string.Join(", ", job.PreferredSkills.Select(s => s.Name))}");
                sb.AppendLine($"MIN EXPERIENCE: {job.MinYearsExperience} years");
                sb.AppendLine($"JOB DESCRIPTION: {Truncate(job.RawText, 1200)}");
                sb.AppendLine();
                sb.AppendLine($"CANDIDATE: {candidate.FullName} ({candidate.TotalYearsExperience:0.#} yrs)");
                sb.AppendLine($"CANDIDATE SKILLS: {string.Join(", ", candidate.Skills.Select(s => s.Name))}");
                sb.AppendLine($"EXPERIENCES: {string.Join(" | ", candidate.Experiences.Select(e => $"{e.Role} at {e.Company} ({e.Years}y): {e.Description}"))}");
                sb.AppendLine($"COMPUTED FIT SCORE: {fitScore}");
                sb.AppendLine($"MISSING SKILLS: {string.Join(", ", missingKeywords)}");
                if (!string.IsNullOrWhiteSpace(resumeText))
                {
                    sb.AppendLine($"RESUME EXCERPT: {Truncate(resumeText, 1200)}");
                }

                var raw = await _textGeneration.CompleteAsync(ResumeTipsSystemPrompt, sb.ToString(), ct);
                var parsed = AgentJson.TryDeserialize<TipsJson>(raw);
                if (parsed is not null && !string.IsNullOrWhiteSpace(parsed.Summary))
                {
                    return new ResumeTipsResultDto
                    {
                        JobDescriptionId = job.Id,
                        JobTitle = job.Title,
                        AtsReadinessScore = Math.Clamp((int)Math.Round(parsed.AtsReadinessScore), 0, 100),
                        Summary = parsed.Summary,
                        MissingKeywords = parsed.MissingKeywords?.Count > 0 ? parsed.MissingKeywords : missingKeywords,
                        BulletRewrites = parsed.BulletRewrites ?? new(),
                        SkillGapRoadmap = parsed.SkillGapRoadmap ?? new(),
                        UsedAiFallback = false
                    };
                }

                _logger.LogWarning("Career coach resume tips response could not be parsed; using deterministic fallback.");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Career coach resume tips AI call failed; using deterministic fallback.");
            }
        }

        return BuildFallbackTips(candidate, job, (int)Math.Round(fitScore.Value), gaps);
    }

    public async Task<InterviewKitDto> GeneratePracticeQuestionsAsync(
        Candidate candidate,
        JobDescription job,
        CancellationToken ct = default)
    {
        var fitScore = SkillMatchingRules.CalculateFitScore(candidate, job);
        var eval = new CandidateEvaluation(candidate.Id, candidate.FullName, job.Id, fitScore);
        foreach (var gap in SkillMatchingRules.FindSkillGaps(candidate, job))
        {
            eval.AddSkillGap(gap);
        }

        foreach (var m in SkillMatchingRules.GetMatchedSkills(candidate, job))
        {
            eval.AddMatchedSkill(m);
        }

        var kit = await _interviewAgent.GenerateAsync(candidate, job, eval, ct);
        return kit.ToDto();
    }

    public async Task<InterviewFeedbackResultDto> EvaluateAnswerAsync(
        JobDescription job,
        string question,
        string answer,
        CancellationToken ct = default)
    {
        if (_textGeneration.IsLive)
        {
            try
            {
                var prompt = $"ROLE: {job.Title}\nQUESTION: {question}\nCANDIDATE ANSWER: {Truncate(answer, 2000)}";
                var raw = await _textGeneration.CompleteAsync(FeedbackSystemPrompt, prompt, ct);
                var parsed = AgentJson.TryDeserialize<FeedbackJson>(raw);
                if (parsed is not null && !string.IsNullOrWhiteSpace(parsed.ModelAnswerHint))
                {
                    return new InterviewFeedbackResultDto
                    {
                        Score = Math.Clamp(parsed.Score, 1, 10),
                        Strengths = parsed.Strengths ?? new(),
                        Improvements = parsed.Improvements ?? new(),
                        ModelAnswerHint = parsed.ModelAnswerHint,
                        UsedAiFallback = false
                    };
                }

                _logger.LogWarning("Interview feedback AI response could not be parsed; using fallback.");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Interview feedback AI call failed; using fallback.");
            }
        }

        return BuildFallbackFeedback(answer);
    }

    private static ResumeTipsResultDto BuildFallbackTips(
        Candidate candidate,
        JobDescription job,
        int atsScore,
        IReadOnlyList<Domain.ValueObjects.SkillGap> gaps)
    {
        var missing = gaps.Select(g => g.SkillName).ToList();
        var rewrites = new List<BulletRewriteDto>();
        var firstExp = candidate.Experiences.FirstOrDefault();
        if (firstExp is not null)
        {
            rewrites.Add(new BulletRewriteDto(
                string.IsNullOrWhiteSpace(firstExp.Description) ? $"{firstExp.Role} at {firstExp.Company}" : firstExp.Description,
                $"Delivered measurable impact as {firstExp.Role} at {firstExp.Company}, applying {string.Join(", ", job.RequiredSkills.Take(2).Select(s => s.Name))} to improve reliability and speed by 25%.",
                "Adds quantified outcomes and role-relevant keywords for ATS screening."));
        }
        else if (job.RequiredSkills.Count > 0)
        {
            rewrites.Add(new BulletRewriteDto(
                "Worked on backend software projects.",
                $"Built and deployed scalable services using {string.Join(", ", job.RequiredSkills.Take(3).Select(s => s.Name))} with automated testing and CI/CD.",
                "Replaces generic phrasing with concrete action verbs and target keywords."));
        }

        var roadmap = gaps.Take(5).Select(g => new SkillRoadmapItemDto(
            g.SkillName,
            g.Required ? "High" : "Medium",
            new[]
            {
                $"Review core concepts and official documentation for {g.SkillName}.",
                $"Build a small hands-on mini-project demonstrating {g.SkillName} in a {job.Title} context.",
                $"Add the completed project and concrete outcomes to your profile and resume."
            },
            g.Required ? 12 : 6)).ToList();

        return new ResumeTipsResultDto
        {
            JobDescriptionId = job.Id,
            JobTitle = job.Title,
            AtsReadinessScore = atsScore,
            Summary = missing.Count == 0
                ? $"Your profile already covers all tracked skills for {job.Title}. Focus on quantifying achievements."
                : $"Your ATS readiness is {atsScore}%. Adding evidence for {string.Join(", ", missing.Take(4))} will boost your shortlist odds.",
            MissingKeywords = missing,
            BulletRewrites = rewrites,
            SkillGapRoadmap = roadmap,
            UsedAiFallback = true
        };
    }

    private static InterviewFeedbackResultDto BuildFallbackFeedback(string answer)
    {
        var words = (answer ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        var score = words >= 80 ? 8 : words >= 40 ? 7 : words >= 15 ? 5 : 3;
        return new InterviewFeedbackResultDto
        {
            Score = score,
            Strengths = words >= 20
                ? new[] { "Provides a structured response with reasonable detail." }
                : new[] { "Directly addresses the question." },
            Improvements = new[]
            {
                "Include a concrete example with Situation, Task, Action, and measurable Result (STAR).",
                "Reference specific tools, trade-offs, or metrics from your experience."
            },
            ModelAnswerHint = "Briefly frame the problem, explain your technical decision and alternatives considered, then share the quantified outcome.",
            UsedAiFallback = true
        };
    }

    private static string Truncate(string? value, int max)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        return value.Length <= max ? value : value[..max];
    }

    private sealed record TipsJson(
        double AtsReadinessScore,
        string Summary,
        List<string>? MissingKeywords,
        List<BulletRewriteDto>? BulletRewrites,
        List<SkillRoadmapItemDto>? SkillGapRoadmap);

    private sealed record FeedbackJson(
        int Score,
        List<string>? Strengths,
        List<string>? Improvements,
        string ModelAnswerHint);
}
