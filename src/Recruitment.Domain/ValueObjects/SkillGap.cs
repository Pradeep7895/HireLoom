namespace Recruitment.Domain.ValueObjects;

/// <summary>
/// A skill the job description asks for that the candidate does not appear to have.
/// </summary>
/// <param name="SkillName">The skill that is missing.</param>
/// <param name="Required">True when the job description marks the skill as mandatory.</param>
/// <param name="Severity">0..1 impact of the gap; 1 means a mandatory skill is missing entirely.</param>
public readonly record struct SkillGap(string SkillName, bool Required, double Severity)
{
    public static SkillGap Missing(string skillName, bool required) =>
        new(skillName, required, required ? 1.0 : 0.5);
}
