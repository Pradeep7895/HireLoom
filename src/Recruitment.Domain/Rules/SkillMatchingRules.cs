using Recruitment.Domain.Entities;
using Recruitment.Domain.ValueObjects;

namespace Recruitment.Domain.Rules;

/// <summary>
/// Deterministic, explainable skill-overlap scoring. Acts as the grounding signal for
/// candidate fit and doubles as an offline fallback whenever the AI service is unreachable.
/// </summary>
public static class SkillMatchingRules
{
    private const double RequiredWeight = 0.7;
    private const double PreferredWeight = 0.2;
    private const double ExperienceWeight = 0.1;

    /// <summary>Returns the distinct candidate skills that satisfy a required or preferred job skill.</summary>
    public static IReadOnlyList<string> GetMatchedSkills(Candidate candidate, JobDescription job)
    {
        var possessedSkills = ToNormalizedSet(candidate);

        return job.RequiredSkills
            .Concat(job.PreferredSkills)
            .Where(jobSkill => possessedSkills.Contains(jobSkill.NormalizedName))
            .Select(jobSkill => jobSkill.Name)
            .Distinct()
            .ToList();
    }

    /// <summary>Reports every required/preferred job skill the candidate does not already have.</summary>
    public static IReadOnlyList<SkillGap> FindSkillGaps(Candidate candidate, JobDescription job)
    {
        var possessedSkills = ToNormalizedSet(candidate);
        var gaps = new List<SkillGap>();

        foreach (var skill in job.RequiredSkills)
        {
            if (!possessedSkills.Contains(skill.NormalizedName))
            {
                gaps.Add(SkillGap.Missing(skill.Name, required: true));
            }
        }

        foreach (var skill in job.PreferredSkills)
        {
            if (!possessedSkills.Contains(skill.NormalizedName))
            {
                gaps.Add(SkillGap.Missing(skill.Name, required: false));
            }
        }

        return gaps;
    }

    /// <summary>
    /// Blends required-skill coverage, preferred-skill coverage and experience adequacy into
    /// a single 0..100 fit score. Required skills carry the most weight, preferred skills less,
    /// and years of experience contributes the remainder.
    /// </summary>
    public static FitScore CalculateFitScore(Candidate candidate, JobDescription job)
    {
        var possessedSkills = ToNormalizedSet(candidate);

        var requiredCoverage = CoverageRatio(job.RequiredSkills, possessedSkills);
        var preferredCoverage = job.PreferredSkills.Count == 0
            ? 1.0
            : CoverageRatio(job.PreferredSkills, possessedSkills);

        var experienceAdequacy = job.MinYearsExperience <= 0
            ? 1.0
            : Math.Clamp(candidate.TotalYearsExperience / job.MinYearsExperience, 0, 1);

        var blended = (requiredCoverage * RequiredWeight)
                     + (preferredCoverage * PreferredWeight)
                     + (experienceAdequacy * ExperienceWeight);

        return FitScore.FromFraction(blended);
    }

    private static double CoverageRatio(IReadOnlyCollection<Skill> jobSkills, HashSet<string> possessedSkills)
    {
        if (jobSkills.Count == 0)
        {
            return 1.0;
        }

        var satisfiedCount = jobSkills.Count(skill => possessedSkills.Contains(skill.NormalizedName));
        return (double)satisfiedCount / jobSkills.Count;
    }

    private static HashSet<string> ToNormalizedSet(Candidate candidate) =>
        candidate.Skills.Select(skill => skill.NormalizedName).ToHashSet();
}
