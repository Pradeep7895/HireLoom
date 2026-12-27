using Recruitment.Domain.Enums;
using Recruitment.Domain.ValueObjects;

namespace Recruitment.Domain.Rules;

/// <summary>
/// Translates a numeric fit score into a hiring recommendation band. Kept as a single
/// source of truth so ranking, matching and reporting never drift out of sync.
/// </summary>
public static class RecommendationPolicy
{
    public static RecommendationLevel Evaluate(FitScore score) => score.Value switch
    {
        >= 85 => RecommendationLevel.StrongShortlist,
        >= 70 => RecommendationLevel.Shortlist,
        >= 50 => RecommendationLevel.Consider,
        >= 30 => RecommendationLevel.Reject,
        _ => RecommendationLevel.StrongReject
    };

    /// <summary>True when the recommendation clears the bar for shortlisting a candidate.</summary>
    public static bool MeetsShortlistBar(RecommendationLevel level) =>
        level is RecommendationLevel.Shortlist or RecommendationLevel.StrongShortlist;
}
