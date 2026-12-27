namespace Recruitment.Application.DTOs;

public record BulletRewriteDto(string Original, string Improved, string Reason);

public record SkillRoadmapItemDto(string Skill, string Priority, IReadOnlyList<string> ActionSteps, int EstimatedHours);

public record ResumeTipsResultDto
{
    public Guid JobDescriptionId { get; init; }
    public string JobTitle { get; init; } = string.Empty;
    public int AtsReadinessScore { get; init; }
    public string Summary { get; init; } = string.Empty;
    public IReadOnlyList<string> MissingKeywords { get; init; } = Array.Empty<string>();
    public IReadOnlyList<BulletRewriteDto> BulletRewrites { get; init; } = Array.Empty<BulletRewriteDto>();
    public IReadOnlyList<SkillRoadmapItemDto> SkillGapRoadmap { get; init; } = Array.Empty<SkillRoadmapItemDto>();
    public bool UsedAiFallback { get; init; }
}

public record InterviewFeedbackRequestDto(
    Guid JobDescriptionId,
    string Question,
    string Answer);

public record InterviewFeedbackResultDto
{
    public int Score { get; init; }
    public IReadOnlyList<string> Strengths { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Improvements { get; init; } = Array.Empty<string>();
    public string ModelAnswerHint { get; init; } = string.Empty;
    public bool UsedAiFallback { get; init; }
}
