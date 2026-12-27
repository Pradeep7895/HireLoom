using Recruitment.Application.DTOs;
using Recruitment.Domain.Entities;
using Recruitment.Domain.Enums;
using Recruitment.Domain.Rules;

namespace Recruitment.Application.Mapping;

/// <summary>Pure mapping helpers between domain entities and transport DTOs.</summary>
public static class DomainMappings
{
    public static CandidateDto ToDto(this Candidate c, Resume? latestResume = null)
    {
        var completeness = ProfileCompletenessCalculator.Evaluate(c, latestResume is not null);
        return new CandidateDto(
            c.Id,
            c.FullName,
            c.Email,
            c.Location,
            c.TotalYearsExperience,
            c.Skills.Select(s => s.Name).ToList())
        {
            Phone = c.Phone,
            Headline = c.Headline,
            SkillDetails = c.Skills.Select(s => new CandidateSkillDto(s.Name, s.Category, s.YearsOfExperience, s.Proficiency)).ToList(),
            Experiences = c.Experiences.Select(e => new CandidateExperienceDto(e.Company, e.Role, e.Years, e.Description)).ToList(),
            Education = c.Education.Select(e => new CandidateEducationDto(e.Institution, e.Degree, e.FieldOfStudy, e.GraduationYear)).ToList(),
            Certifications = c.Certifications.Select(cert => new CandidateCertificationDto(cert.Name, cert.Issuer, cert.Year)).ToList(),
            LatestResumeId = latestResume?.Id,
            LatestResumeFileName = latestResume?.FileName,
            Completeness = new ProfileCompletenessDto(
                completeness.Score,
                completeness.Items.Select(i => new ProfileCompletenessItemDto(i.Label, i.Weight, i.Completed, i.ActionUrl)).ToList()),
            SocialLinks = new SocialLinksDto(c.SocialLinks.GitHubUrl, c.SocialLinks.LinkedInUrl, c.SocialLinks.PortfolioUrl),
            JobPreferences = new JobPreferencesDto(
                c.JobPreferences.PreferredWorkMode,
                c.JobPreferences.TargetRoles,
                c.JobPreferences.PreferredLocations,
                c.JobPreferences.NoticePeriod,
                c.JobPreferences.ExpectedSalaryRange,
                c.JobPreferences.OpenToWork)
        };
    }

    public static ResumeVersionDto ToVersionDto(this Resume r) =>
        new(r.Id, r.FileName, r.Status, r.IsActive, r.CreatedAtUtc);

    public static JobApplicationDto ToDto(this JobApplication a) =>
        new(
            a.Id,
            a.CandidateId,
            a.CandidateName,
            a.JobDescriptionId,
            a.JobTitle,
            a.Status,
            a.FitScore,
            a.RecruiterNotes,
            a.CreatedAtUtc,
            a.UpdatedAtUtc,
            a.StatusHistory.Select(h => new ApplicationStatusChangeDto(h.Status, h.ChangedAtUtc, h.ChangedBy, h.Note)).ToList(),
            a.ScheduledInterview is { } iv
                ? new InterviewScheduleDto(
                    iv.ScheduledAtUtc,
                    iv.DurationMinutes,
                    iv.Format,
                    iv.LocationOrLink,
                    iv.InterviewerName,
                    iv.Notes,
                    iv.ScheduledByUtc,
                    iv.ScheduledBy)
                : null);

    public static JobMatchPreviewDto ToMatchPreview(this JobDescription job, Candidate? candidate, JobApplication? application = null, bool isSaved = false)
    {
        if (candidate is null)
        {
            return new JobMatchPreviewDto
            {
                Job = job.ToDto(),
                HasProfile = false,
                IsSaved = isSaved
            };
        }

        var fitScore = SkillMatchingRules.CalculateFitScore(candidate, job);
        var matched = SkillMatchingRules.GetMatchedSkills(candidate, job);
        var gaps = SkillMatchingRules.FindSkillGaps(candidate, job);

        return new JobMatchPreviewDto
        {
            Job = job.ToDto(),
            HasProfile = true,
            FitScore = fitScore.Value,
            Recommendation = RecommendationPolicy.Evaluate(fitScore),
            MatchedSkills = matched,
            MissingRequiredSkills = gaps.Where(g => g.Required).Select(g => g.SkillName).ToList(),
            MissingPreferredSkills = gaps.Where(g => !g.Required).Select(g => g.SkillName).ToList(),
            HasApplied = application is not null,
            ApplicationStatus = application?.Status,
            IsSaved = isSaved
        };
    }

    public static JobDescriptionDto ToDto(this JobDescription j) => new(
        j.Id,
        j.Title,
        j.Department,
        j.MinYearsExperience,
        j.RequiredSkills.Select(s => s.Name).ToList(),
        j.PreferredSkills.Select(s => s.Name).ToList())
    {
        IsOpen = j.IsOpen,
        RawText = j.RawText
    };

    public static CandidateEvaluationDto ToDto(this CandidateEvaluation e) => new()
    {
        CandidateId = e.CandidateId,
        CandidateName = e.CandidateName,
        JobDescriptionId = e.JobDescriptionId,
        FitScore = e.FitScore.Value,
        Summary = e.Summary,
        Reasoning = e.Reasoning,
        ReviewerApproved = e.ReviewerApproved,
        ReviewerNotes = e.ReviewerNotes,
        MatchedSkills = e.MatchedSkills.ToList(),
        SkillGaps = e.SkillGaps.Select(g => new SkillGapDto(g.SkillName, g.Required, g.Severity)).ToList(),
        Citations = e.Citations.Select(c => new CitationDto(c.SourceId, c.SourceName, c.Snippet, c.Score)).ToList()
    };

    public static InterviewKitDto ToDto(this InterviewKit kit) => new(
        kit.CandidateId,
        kit.JobDescriptionId,
        kit.Questions.Select(q => new InterviewQuestionDto(
            q.Text, q.Type, q.Difficulty, q.EvaluationCriteria, q.TargetSkill)).ToList());

    public static CandidateRankingDto ToDto(this CandidateRanking r) => new(
        r.JobDescriptionId,
        r.JobTitle,
        r.ReviewerApproved,
        r.Candidates.Select(c => new RankedCandidateDto(
            c.CandidateId, c.CandidateName, c.Rank, c.Score.Value, c.Recommendation, c.Justification)).ToList());

    public static AuditEntryDto ToDto(this AuditEntry a) => new(
        a.Id, a.CreatedAtUtc, a.Actor, a.Action, a.EntityType, a.EntityId, a.Details);

    public static RecruiterCandidateReviewDto ToDto(this RecruiterCandidateReview r) => new(
        r.CandidateId,
        r.StarRating,
        r.Tags.ToList(),
        r.Notes.Select(n => new RecruiterNoteDto(n.Id, n.Author, n.Content, n.CreatedAtUtc)).ToList(),
        r.UpdatedAtUtc);
}
