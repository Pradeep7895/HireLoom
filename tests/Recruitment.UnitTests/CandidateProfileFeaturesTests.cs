using Recruitment.Application.Mapping;
using Recruitment.Domain.Entities;
using Recruitment.Domain.Enums;
using Recruitment.Domain.Rules;
using Recruitment.Infrastructure.Persistence;
using Xunit;

namespace Recruitment.UnitTests;

public class CandidateProfileFeaturesTests
{
    [Fact]
    public void Completeness_WeightsAlwaysSumTo100()
    {
        var c = new Candidate("Minimal");
        var res = ProfileCompletenessCalculator.Evaluate(c, hasResume: false);
        Assert.Equal(100, res.Items.Sum(i => i.Weight));
        Assert.Equal(0, res.Score);
    }

    [Fact]
    public void Completeness_FullProfile_Scores100()
    {
        var c = new Candidate("Priya Nair", "priya@x.com", "+91-99999", "Mumbai");
        c.AddSkill(new Skill("C#", SkillCategory.Technical, 6));
        c.AddSkill(new Skill("Azure", SkillCategory.Tool, 4));
        c.AddSkill(new Skill("Leadership", SkillCategory.Soft, 3));
        c.AddExperience(new Experience { Company = "CloudWave", Role = "Staff Engineer", Years = 4 });
        c.AddEducation(new Education { Institution = "IIT", Degree = "B.Tech", FieldOfStudy = "CS", GraduationYear = 2018 });
        c.AddCertification(new Certification { Name = "AZ-204", Issuer = "Microsoft", Year = 2023 });

        var res = ProfileCompletenessCalculator.Evaluate(c, hasResume: true);
        Assert.Equal(100, res.Score);
        Assert.All(res.Items, i => Assert.True(i.Completed));
    }

    [Fact]
    public void ToDto_IncludesAllRichProfileFieldsAndResumeLink()
    {
        var c = new Candidate("Priya Nair", "priya@x.com", "+91-99999", "Mumbai");
        c.AddSkill(new Skill("C#", SkillCategory.Technical, 6));
        c.AddSkill(new Skill("Communication", SkillCategory.Soft));
        c.AddExperience(new Experience { Company = "Acme", Role = "Lead", Years = 4, Description = "Led APIs" });
        c.AddEducation(new Education { Institution = "IIT", Degree = "B.Tech", FieldOfStudy = "CS", GraduationYear = 2018 });
        c.AddCertification(new Certification { Name = "CKAD", Issuer = "CNCF", Year = 2024 });

        var resume = new Resume("priya_cv.pdf", "resumes/priya_cv.pdf");
        resume.MarkParsed(c.Id);

        var dto = c.ToDto(resume);

        Assert.Equal("+91-99999", dto.Phone);
        Assert.Equal(2, dto.SkillDetails.Count);
        Assert.Contains(dto.SkillDetails, s => s.Name == "Communication" && s.Category == SkillCategory.Soft);
        Assert.Single(dto.Experiences);
        Assert.Single(dto.Education);
        Assert.Single(dto.Certifications);
        Assert.Equal(resume.Id, dto.LatestResumeId);
        Assert.Equal("priya_cv.pdf", dto.LatestResumeFileName);
        Assert.NotNull(dto.Completeness);
        Assert.Equal(85, dto.Completeness!.Score); // missing 3+ skills (15%)
    }

    [Fact]
    public void ToMatchPreview_ReturnsNoProfileOrComputesMatchedAndMissingSkills()
    {
        var job = new JobDescription("Backend Engineer", "Build APIs", "Platform", minYearsExperience: 4);
        job.AddRequiredSkill(new Skill("C#"));
        job.AddRequiredSkill(new Skill("SQL"));
        job.AddPreferredSkill(new Skill("Docker"));

        var noProfile = job.ToMatchPreview(null);
        Assert.False(noProfile.HasProfile);
        Assert.Null(noProfile.FitScore);

        var c = new Candidate("Alice");
        c.AddSkill(new Skill("C#"));
        c.SetTotalYearsExperience(4);

        var preview = job.ToMatchPreview(c);
        Assert.True(preview.HasProfile);
        Assert.Equal(45.0, preview.FitScore!.Value, 1); // 1/2 req (35) + 0/1 pref (0) + 4/4 exp (10)
        Assert.Equal(RecommendationLevel.Reject, preview.Recommendation);
        Assert.Equal(new[] { "C#" }, preview.MatchedSkills);
        Assert.Equal(new[] { "SQL" }, preview.MissingRequiredSkills);
        Assert.Equal(new[] { "Docker" }, preview.MissingPreferredSkills);
    }

    [Fact]
    public async Task InMemoryRepo_GetLatestResumeForCandidateAsync_ReturnsNewest()
    {
        var repo = new InMemoryTalentRepository();
        var cid = Guid.NewGuid();
        var older = new Resume("old.pdf", "resumes/old.pdf");
        older.MarkParsed(cid);
        await repo.AddResumeAsync(older);

        await Task.Delay(15);

        var newer = new Resume("new.pdf", "resumes/new.pdf");
        newer.MarkParsed(cid);
        await repo.AddResumeAsync(newer);

        var latest = await repo.GetLatestResumeForCandidateAsync(cid);
        Assert.NotNull(latest);
        Assert.Equal("new.pdf", latest!.FileName);
    }
}
