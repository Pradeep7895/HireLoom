using Recruitment.Domain.Enums;

namespace Recruitment.Domain.Entities;

/// <summary>One AI-generated interview question, plus how to evaluate the answer.</summary>
public class InterviewQuestion
{
    public string Text { get; init; } = string.Empty;
    public QuestionType Type { get; init; }
    public DifficultyLevel Difficulty { get; init; }
    public string? EvaluationCriteria { get; init; }
    public string? TargetSkill { get; init; }
}
