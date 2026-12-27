using Recruitment.Domain.Entities;

namespace Recruitment.Domain.Rules;

/// <summary>A single item contributing to a candidate's profile completeness score.</summary>
public sealed record ProfileCompletenessItem(string Label, int Weight, bool Completed, string ActionUrl);

/// <summary>Computed profile completeness score (0..100) and actionable checklist.</summary>
public sealed record ProfileCompleteness(int Score, IReadOnlyList<ProfileCompletenessItem> Items);

/// <summary>
/// Deterministic profile completeness rule used by both candidate self-service and
/// recruiter candidate detail views. Weights sum to 100.
/// </summary>
public static class ProfileCompletenessCalculator
{
    public static ProfileCompleteness Evaluate(Candidate candidate, bool hasResume)
    {
        var items = new List<ProfileCompletenessItem>
        {
            new("Upload a resume", 25, hasResume, "/Resume"),
            new("Name & email address", 15, !string.IsNullOrWhiteSpace(candidate.FullName) && !string.IsNullOrWhiteSpace(candidate.Email), "/Portal/Profile?edit=1"),
            new("Phone number", 10, !string.IsNullOrWhiteSpace(candidate.Phone), "/Portal/Profile?edit=1"),
            new("Location", 10, !string.IsNullOrWhiteSpace(candidate.Location), "/Portal/Profile?edit=1"),
            new("Skills (3+ listed)", 15, candidate.Skills.Count >= 3, "/Portal/Profile?edit=1"),
            new("Work experience (1+ role)", 15, candidate.Experiences.Count >= 1, "/Portal/Profile?edit=1"),
            new("Education history", 5, candidate.Education.Count >= 1, "/Portal/Profile?edit=1"),
            new("Certifications", 5, candidate.Certifications.Count >= 1, "/Portal/Profile?edit=1")
        };

        var score = items.Where(i => i.Completed).Sum(i => i.Weight);
        return new ProfileCompleteness(score, items);
    }
}
