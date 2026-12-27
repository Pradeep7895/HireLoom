using Recruitment.Domain.Enums;
using Recruitment.Domain.ValueObjects;

namespace Recruitment.Domain.Entities;

/// <summary>One candidate's slot within a ranked shortlist.</summary>
public class RankedCandidate
{
    public Guid CandidateId { get; init; }
    public string CandidateName { get; init; } = string.Empty;
    public int Rank { get; set; }
    public FitScore Score { get; init; }
    public RecommendationLevel Recommendation { get; init; }
    public string Justification { get; init; } = string.Empty;
}
