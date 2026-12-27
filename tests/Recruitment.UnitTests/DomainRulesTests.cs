using Recruitment.Domain.Common;
using Recruitment.Domain.Entities;
using Recruitment.Domain.Enums;
using Recruitment.Domain.Rules;
using Recruitment.Domain.ValueObjects;
using Xunit;

namespace Recruitment.UnitTests;

public class DomainRulesTests
{
    [Fact]
    public void FitScore_WeightsRequiredPreferredAndExperienceCorrectly()
    {
        var candidate = new Candidate("Priya Nair");
        candidate.AddSkill(new Skill("C#"));
        candidate.AddSkill(new Skill("sql")); // case-insensitive match
        candidate.SetTotalYearsExperience(2); // half of 4 min years

        var job = new JobDescription("Backend Dev", "Build APIs", "Eng", minYearsExperience: 4);
        job.AddRequiredSkill(new Skill("C#"));
        job.AddRequiredSkill(new Skill("SQL"));
        job.AddPreferredSkill(new Skill("Docker"));
        job.AddPreferredSkill(new Skill("Azure"));

        // Required: 2/2 * 70 = 70, Preferred: 0/2 * 20 = 0, Exp: 2/4 * 10 = 5 => 75
        var score = SkillMatchingRules.CalculateFitScore(candidate, job);
        Assert.Equal(75.0, score.Value, 1);

        var matched = SkillMatchingRules.GetMatchedSkills(candidate, job);
        Assert.Equal(2, matched.Count);

        var gaps = SkillMatchingRules.FindSkillGaps(candidate, job);
        Assert.Equal(2, gaps.Count);
        Assert.All(gaps, g => Assert.False(g.Required));
    }

    [Theory]
    [InlineData(90, RecommendationLevel.StrongShortlist)]
    [InlineData(85, RecommendationLevel.StrongShortlist)]
    [InlineData(75, RecommendationLevel.Shortlist)]
    [InlineData(55, RecommendationLevel.Consider)]
    [InlineData(35, RecommendationLevel.Reject)]
    [InlineData(10, RecommendationLevel.StrongReject)]
    public void RecommendationPolicy_MapsScoreBands(double score, RecommendationLevel expected)
    {
        Assert.Equal(expected, RecommendationPolicy.Evaluate(new FitScore(score)));
    }

    [Fact]
    public void JobDescription_EmptyTitle_ThrowsDomainException()
    {
        Assert.Throws<DomainException>(() => new JobDescription("   ", "Some text"));
    }

    [Fact]
    public void Candidate_IgnoresDuplicateSkills_CaseInsensitive()
    {
        var c = new Candidate("Alice");
        c.AddSkill(new Skill("Docker"));
        c.AddSkill(new Skill("docker"));
        Assert.Single(c.Skills);
    }

    [Fact]
    public void Ranking_OrdersDescendingAndAssignsContiguousRanks()
    {
        var ranking = new CandidateRanking(Guid.NewGuid(), "Engineer");
        ranking.SetCandidates(new[]
        {
            new RankedCandidate { CandidateId = Guid.NewGuid(), CandidateName = "Low", Score = new FitScore(20) },
            new RankedCandidate { CandidateId = Guid.NewGuid(), CandidateName = "High", Score = new FitScore(95) },
            new RankedCandidate { CandidateId = Guid.NewGuid(), CandidateName = "Mid", Score = new FitScore(60) }
        });

        Assert.Equal(new[] { "High", "Mid", "Low" }, ranking.Candidates.Select(c => c.CandidateName));
        Assert.Equal(new[] { 1, 2, 3 }, ranking.Candidates.Select(c => c.Rank));
    }
}
