using Recruitment.Domain.Enums;

namespace Recruitment.Domain.Entities;

/// <summary>
/// A skill either extracted from a resume, added inline by a candidate, or requested by a job description.
/// </summary>
public class Skill
{
    public string Name { get; }
    public SkillCategory Category { get; }
    public int? YearsOfExperience { get; }
    public SkillProficiency Proficiency { get; }

    public Skill(
        string name,
        SkillCategory category = SkillCategory.Technical,
        int? yearsOfExperience = null,
        SkillProficiency proficiency = SkillProficiency.Intermediate)
    {
        Name = string.IsNullOrWhiteSpace(name)
            ? throw new ArgumentException("Skill name is required.", nameof(name))
            : name.Trim();
        Category = category;
        YearsOfExperience = yearsOfExperience;
        Proficiency = proficiency;
    }

    /// <summary>Lower-cased key used to compare skills without worrying about casing.</summary>
    public string NormalizedName => Name.ToLowerInvariant();
}
