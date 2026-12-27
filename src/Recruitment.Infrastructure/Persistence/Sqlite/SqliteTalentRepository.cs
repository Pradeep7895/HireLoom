using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Recruitment.Application.Abstractions.Persistence;
using Recruitment.Domain.Common;
using Recruitment.Domain.Entities;
using Recruitment.Domain.Enums;
using Recruitment.Domain.ValueObjects;

namespace Recruitment.Infrastructure.Persistence.Sqlite;

/// <summary>
/// Durable SQLite implementation of <see cref="ITalentRepository"/> using an
/// <see cref="IDbContextFactory{TContext}"/> so the repository stays thread-safe as a singleton.
/// </summary>
public class SqliteTalentRepository : ITalentRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly PropertyInfo EntityIdProp =
        typeof(Entity).GetProperty(nameof(Entity.Id), BindingFlags.Instance | BindingFlags.Public)!;

    private static readonly PropertyInfo EntityCreatedProp =
        typeof(Entity).GetProperty(nameof(Entity.CreatedAtUtc), BindingFlags.Instance | BindingFlags.Public)!;

    private readonly IDbContextFactory<RecruitmentDbContext> _dbFactory;

    public SqliteTalentRepository(IDbContextFactory<RecruitmentDbContext> dbFactory) => _dbFactory = dbFactory;

    // ----- Candidates -----

    public async Task AddCandidateAsync(Candidate candidate, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var row = ToCandidateRow(candidate);
        var existing = await db.Candidates.FindAsync(new object[] { row.Id }, ct);
        if (existing is null)
        {
            db.Candidates.Add(row);
        }
        else
        {
            db.Entry(existing).CurrentValues.SetValues(row);
        }

        await db.SaveChangesAsync(ct);
    }

    public Task UpdateCandidateAsync(Candidate candidate, CancellationToken ct = default) =>
        AddCandidateAsync(candidate, ct);

    public async Task<Candidate?> GetCandidateAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var row = await db.Candidates.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return row is null ? null : FromCandidateRow(row);
    }

    public async Task<IReadOnlyList<Candidate>> ListCandidatesAsync(CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var rows = await db.Candidates.AsNoTracking().ToListAsync(ct);
        return rows.OrderByDescending(r => r.CreatedAtUtc).Select(FromCandidateRow).ToList();
    }

    // ----- Resumes -----

    public async Task AddResumeAsync(Resume resume, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        db.Resumes.Add(ToResumeRow(resume));
        await db.SaveChangesAsync(ct);
    }

    public async Task UpdateResumeAsync(Resume resume, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var row = ToResumeRow(resume);
        var existing = await db.Resumes.FindAsync(new object[] { row.Id }, ct);
        if (existing is null)
        {
            db.Resumes.Add(row);
        }
        else
        {
            db.Entry(existing).CurrentValues.SetValues(row);
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task<Resume?> GetResumeAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var row = await db.Resumes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return row is null ? null : FromResumeRow(row);
    }

    public async Task<Resume?> GetLatestResumeForCandidateAsync(Guid candidateId, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var rows = await db.Resumes.AsNoTracking()
            .Where(x => x.CandidateId == candidateId)
            .ToListAsync(ct);
        var latest = rows
            .OrderByDescending(r => r.IsActive)
            .ThenByDescending(r => r.CreatedAtUtc)
            .FirstOrDefault();
        return latest is null ? null : FromResumeRow(latest);
    }

    public async Task<IReadOnlyList<Resume>> ListResumesForCandidateAsync(Guid candidateId, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var rows = await db.Resumes.AsNoTracking()
            .Where(x => x.CandidateId == candidateId)
            .ToListAsync(ct);
        return rows
            .OrderByDescending(r => r.IsActive)
            .ThenByDescending(r => r.CreatedAtUtc)
            .Select(FromResumeRow)
            .ToList();
    }

    public async Task<IReadOnlyList<Resume>> ListAllResumesAsync(CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var rows = await db.Resumes.AsNoTracking().ToListAsync(ct);
        return rows.OrderByDescending(r => r.CreatedAtUtc).Select(FromResumeRow).ToList();
    }

    public async Task SetActiveResumeAsync(Guid candidateId, Guid resumeId, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var rows = await db.Resumes.Where(x => x.CandidateId == candidateId).ToListAsync(ct);
        foreach (var row in rows)
        {
            row.IsActive = row.Id == resumeId;
        }

        await db.SaveChangesAsync(ct);
    }

    // ----- Applications -----

    public async Task AddApplicationAsync(JobApplication application, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        db.Applications.Add(ToApplicationRow(application));
        await db.SaveChangesAsync(ct);
    }

    public async Task UpdateApplicationAsync(JobApplication application, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var row = ToApplicationRow(application);
        var existing = await db.Applications.FindAsync(new object[] { row.Id }, ct);
        if (existing is null)
        {
            db.Applications.Add(row);
        }
        else
        {
            db.Entry(existing).CurrentValues.SetValues(row);
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task<JobApplication?> GetApplicationAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var row = await db.Applications.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return row is null ? null : FromApplicationRow(row);
    }

    public async Task<JobApplication?> GetApplicationByCandidateAndJobAsync(Guid candidateId, Guid jobDescriptionId, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var row = await db.Applications.AsNoTracking()
            .FirstOrDefaultAsync(x => x.CandidateId == candidateId && x.JobDescriptionId == jobDescriptionId, ct);
        return row is null ? null : FromApplicationRow(row);
    }

    public async Task<IReadOnlyList<JobApplication>> ListApplicationsForCandidateAsync(Guid candidateId, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var rows = await db.Applications.AsNoTracking()
            .Where(x => x.CandidateId == candidateId)
            .ToListAsync(ct);
        return rows.OrderByDescending(r => r.UpdatedAtUtc).Select(FromApplicationRow).ToList();
    }

    public async Task<IReadOnlyList<JobApplication>> ListApplicationsAsync(Guid? jobDescriptionId = null, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        IQueryable<ApplicationRow> q = db.Applications.AsNoTracking();
        if (jobDescriptionId is { } jid)
        {
            q = q.Where(x => x.JobDescriptionId == jid);
        }

        var rows = await q.ToListAsync(ct);
        return rows.OrderByDescending(r => r.UpdatedAtUtc).Select(FromApplicationRow).ToList();
    }

    // ----- Saved / bookmarked jobs -----

    public async Task SaveJobAsync(Guid candidateId, Guid jobDescriptionId, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var existing = await db.SavedJobs.FindAsync(new object[] { candidateId, jobDescriptionId }, ct);
        if (existing is null)
        {
            db.SavedJobs.Add(new SavedJobRow
            {
                CandidateId = candidateId,
                JobDescriptionId = jobDescriptionId,
                SavedAtUtc = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task UnsaveJobAsync(Guid candidateId, Guid jobDescriptionId, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var existing = await db.SavedJobs.FindAsync(new object[] { candidateId, jobDescriptionId }, ct);
        if (existing is not null)
        {
            db.SavedJobs.Remove(existing);
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task<IReadOnlyList<Guid>> ListSavedJobIdsAsync(Guid candidateId, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var rows = await db.SavedJobs.AsNoTracking()
            .Where(x => x.CandidateId == candidateId)
            .ToListAsync(ct);
        return rows.OrderByDescending(x => x.SavedAtUtc).Select(x => x.JobDescriptionId).ToList();
    }

    public async Task<IReadOnlyDictionary<Guid, int>> GetAllSavedJobCountsAsync(CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var rows = await db.SavedJobs.AsNoTracking().ToListAsync(ct);
        return rows.GroupBy(x => x.JobDescriptionId).ToDictionary(g => g.Key, g => g.Count());
    }

    // ----- Recruiter private candidate reviews -----

    public async Task<RecruiterCandidateReview?> GetRecruiterReviewAsync(Guid candidateId, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var row = await db.RecruiterReviews.AsNoTracking().FirstOrDefaultAsync(x => x.CandidateId == candidateId, ct);
        return row is null ? null : FromReviewRow(row);
    }

    public async Task SaveRecruiterReviewAsync(RecruiterCandidateReview review, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var row = new RecruiterReviewRow
        {
            CandidateId = review.CandidateId,
            StarRating = review.StarRating,
            TagsJson = JsonSerializer.Serialize(review.Tags, JsonOptions),
            NotesJson = JsonSerializer.Serialize(review.Notes, JsonOptions),
            UpdatedAtUtc = review.UpdatedAtUtc
        };

        var existing = await db.RecruiterReviews.FindAsync(new object[] { row.CandidateId }, ct);
        if (existing is null)
        {
            db.RecruiterReviews.Add(row);
        }
        else
        {
            db.Entry(existing).CurrentValues.SetValues(row);
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<RecruiterCandidateReview>> ListAllRecruiterReviewsAsync(CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var rows = await db.RecruiterReviews.AsNoTracking().ToListAsync(ct);
        return rows.Select(FromReviewRow).ToList();
    }

    public async Task DeleteCandidateDataAsync(Guid candidateId, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var cand = await db.Candidates.FindAsync(new object[] { candidateId }, ct);
        if (cand is not null) db.Candidates.Remove(cand);

        var rev = await db.RecruiterReviews.FindAsync(new object[] { candidateId }, ct);
        if (rev is not null) db.RecruiterReviews.Remove(rev);

        db.Resumes.RemoveRange(await db.Resumes.Where(r => r.CandidateId == candidateId).ToListAsync(ct));
        db.Applications.RemoveRange(await db.Applications.Where(a => a.CandidateId == candidateId).ToListAsync(ct));
        db.SavedJobs.RemoveRange(await db.SavedJobs.Where(s => s.CandidateId == candidateId).ToListAsync(ct));
        db.Evaluations.RemoveRange(await db.Evaluations.Where(e => e.CandidateId == candidateId).ToListAsync(ct));
        db.InterviewKits.RemoveRange(await db.InterviewKits.Where(k => k.CandidateId == candidateId).ToListAsync(ct));

        await db.SaveChangesAsync(ct);
    }

    // ----- Job descriptions -----

    public async Task AddJobDescriptionAsync(JobDescription jobDescription, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var row = ToJobRow(jobDescription);
        var existing = await db.JobDescriptions.FindAsync(new object[] { row.Id }, ct);
        if (existing is null)
        {
            db.JobDescriptions.Add(row);
        }
        else
        {
            db.Entry(existing).CurrentValues.SetValues(row);
        }

        await db.SaveChangesAsync(ct);
    }

    public Task UpdateJobDescriptionAsync(JobDescription jobDescription, CancellationToken ct = default) =>
        AddJobDescriptionAsync(jobDescription, ct);

    public async Task DeleteJobDescriptionAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var job = await db.JobDescriptions.FindAsync(new object[] { id }, ct);
        if (job is not null) db.JobDescriptions.Remove(job);

        var ranking = await db.Rankings.FindAsync(new object[] { id }, ct);
        if (ranking is not null) db.Rankings.Remove(ranking);

        db.Evaluations.RemoveRange(await db.Evaluations.Where(e => e.JobDescriptionId == id).ToListAsync(ct));
        db.InterviewKits.RemoveRange(await db.InterviewKits.Where(k => k.JobDescriptionId == id).ToListAsync(ct));
        db.Applications.RemoveRange(await db.Applications.Where(a => a.JobDescriptionId == id).ToListAsync(ct));
        db.SavedJobs.RemoveRange(await db.SavedJobs.Where(s => s.JobDescriptionId == id).ToListAsync(ct));

        await db.SaveChangesAsync(ct);
    }

    public async Task<JobDescription?> GetJobDescriptionAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var row = await db.JobDescriptions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return row is null ? null : FromJobRow(row);
    }

    public async Task<IReadOnlyList<JobDescription>> ListJobDescriptionsAsync(CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var rows = await db.JobDescriptions.AsNoTracking().ToListAsync(ct);
        return rows.OrderByDescending(r => r.CreatedAtUtc).Select(FromJobRow).ToList();
    }

    // ----- Evaluations -----

    public async Task SaveEvaluationAsync(CandidateEvaluation evaluation, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var row = ToEvaluationRow(evaluation);
        var existing = await db.Evaluations.FindAsync(new object[] { row.Id }, ct);
        if (existing is null)
        {
            db.Evaluations.Add(row);
        }
        else
        {
            db.Entry(existing).CurrentValues.SetValues(row);
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<CandidateEvaluation>> GetEvaluationsForJobAsync(Guid jobDescriptionId, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var rows = await db.Evaluations.AsNoTracking()
            .Where(x => x.JobDescriptionId == jobDescriptionId)
            .ToListAsync(ct);
        return rows.Select(FromEvaluationRow).ToList();
    }

    public async Task<IReadOnlyList<CandidateEvaluation>> ListAllEvaluationsAsync(CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var rows = await db.Evaluations.AsNoTracking().ToListAsync(ct);
        return rows.Select(FromEvaluationRow).ToList();
    }

    // ----- Interview kits -----

    public async Task SaveInterviewKitAsync(InterviewKit kit, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var row = ToInterviewKitRow(kit);
        var existing = await db.InterviewKits.FindAsync(new object[] { row.Id }, ct);
        if (existing is null)
        {
            db.InterviewKits.Add(row);
        }
        else
        {
            db.Entry(existing).CurrentValues.SetValues(row);
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<InterviewKit>> GetInterviewKitsForJobAsync(Guid jobDescriptionId, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var rows = await db.InterviewKits.AsNoTracking()
            .Where(x => x.JobDescriptionId == jobDescriptionId)
            .ToListAsync(ct);
        return rows.Select(FromInterviewKitRow).ToList();
    }

    // ----- Rankings -----

    public async Task SaveRankingAsync(CandidateRanking ranking, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var row = ToRankingRow(ranking);
        var existing = await db.Rankings.FindAsync(new object[] { row.JobDescriptionId }, ct);
        if (existing is null)
        {
            db.Rankings.Add(row);
        }
        else
        {
            db.Entry(existing).CurrentValues.SetValues(row);
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task<CandidateRanking?> GetRankingForJobAsync(Guid jobDescriptionId, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var row = await db.Rankings.AsNoTracking()
            .FirstOrDefaultAsync(x => x.JobDescriptionId == jobDescriptionId, ct);
        return row is null ? null : FromRankingRow(row);
    }

    public async Task<IReadOnlyList<CandidateRanking>> ListAllRankingsAsync(CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var rows = await db.Rankings.AsNoTracking().ToListAsync(ct);
        return rows.Select(FromRankingRow).ToList();
    }

    // ----- Mapping helpers -----

    private static void RestoreIdentity(Entity entity, Guid id, DateTimeOffset createdAtUtc)
    {
        EntityIdProp.SetValue(entity, id);
        EntityCreatedProp.SetValue(entity, createdAtUtc);
    }

    private static CandidateRow ToCandidateRow(Candidate c) => new()
    {
        Id = c.Id,
        CreatedAtUtc = c.CreatedAtUtc,
        FullName = c.FullName,
        Email = c.Email,
        Phone = c.Phone,
        Location = c.Location,
        Headline = c.Headline,
        TotalYearsExperience = c.TotalYearsExperience,
        SkillsJson = JsonSerializer.Serialize(c.Skills.Select(s => new SkillData(s.Name, s.Category, s.YearsOfExperience, s.Proficiency)), JsonOptions),
        ExperiencesJson = JsonSerializer.Serialize(c.Experiences, JsonOptions),
        EducationJson = JsonSerializer.Serialize(c.Education, JsonOptions),
        CertificationsJson = JsonSerializer.Serialize(c.Certifications, JsonOptions),
        SocialLinksJson = JsonSerializer.Serialize(c.SocialLinks, JsonOptions),
        JobPreferencesJson = JsonSerializer.Serialize(c.JobPreferences, JsonOptions)
    };

    private static Candidate FromCandidateRow(CandidateRow r)
    {
        var c = new Candidate(r.FullName, r.Email, r.Phone, r.Location, r.Headline);
        RestoreIdentity(c, r.Id, r.CreatedAtUtc);

        foreach (var s in JsonSerializer.Deserialize<List<SkillData>>(r.SkillsJson, JsonOptions) ?? new())
        {
            c.AddSkill(new Skill(s.Name, s.Category, s.YearsOfExperience, s.Proficiency));
        }

        foreach (var e in JsonSerializer.Deserialize<List<Experience>>(r.ExperiencesJson, JsonOptions) ?? new())
        {
            c.AddExperience(e);
        }

        foreach (var ed in JsonSerializer.Deserialize<List<Education>>(r.EducationJson, JsonOptions) ?? new())
        {
            c.AddEducation(ed);
        }

        foreach (var cert in JsonSerializer.Deserialize<List<Certification>>(r.CertificationsJson, JsonOptions) ?? new())
        {
            c.AddCertification(cert);
        }

        c.SetTotalYearsExperience(r.TotalYearsExperience);
        if (!string.IsNullOrWhiteSpace(r.SocialLinksJson))
        {
            c.SetSocialLinks(JsonSerializer.Deserialize<SocialLinks>(r.SocialLinksJson, JsonOptions));
        }
        if (!string.IsNullOrWhiteSpace(r.JobPreferencesJson))
        {
            c.SetJobPreferences(JsonSerializer.Deserialize<JobPreferences>(r.JobPreferencesJson, JsonOptions));
        }
        return c;
    }

    private static ResumeRow ToResumeRow(Resume r) => new()
    {
        Id = r.Id,
        CreatedAtUtc = r.CreatedAtUtc,
        CandidateId = r.CandidateId,
        FileName = r.FileName,
        BlobPath = r.BlobPath,
        RawText = r.RawText,
        Status = r.Status.ToString(),
        FailureReason = r.FailureReason,
        IsActive = r.IsActive
    };

    private static Resume FromResumeRow(ResumeRow r)
    {
        var resume = new Resume(r.FileName, r.BlobPath);
        RestoreIdentity(resume, r.Id, r.CreatedAtUtc);
        resume.SetActive(r.IsActive);

        if (r.RawText is not null)
        {
            resume.MarkExtracted(r.RawText);
        }

        if (r.CandidateId is { } cid)
        {
            resume.MarkParsed(cid);
        }

        var status = Enum.TryParse<ResumeStatus>(r.Status, true, out var parsed) ? parsed : ResumeStatus.Uploaded;
        switch (status)
        {
            case ResumeStatus.Embedded:
                resume.MarkEmbedded();
                break;
            case ResumeStatus.Evaluated:
                resume.MarkEvaluated();
                break;
            case ResumeStatus.Failed:
                resume.MarkFailed(r.FailureReason ?? "Processing failed.");
                break;
        }

        return resume;
    }

    private static ApplicationRow ToApplicationRow(JobApplication a) => new()
    {
        Id = a.Id,
        CreatedAtUtc = a.CreatedAtUtc,
        UpdatedAtUtc = a.UpdatedAtUtc,
        CandidateId = a.CandidateId,
        CandidateName = a.CandidateName,
        JobDescriptionId = a.JobDescriptionId,
        JobTitle = a.JobTitle,
        Status = a.Status.ToString(),
        FitScore = a.FitScore,
        RecruiterNotes = a.RecruiterNotes,
        HistoryJson = JsonSerializer.Serialize(a.StatusHistory, JsonOptions),
        InterviewScheduleJson = a.ScheduledInterview is null
            ? null
            : JsonSerializer.Serialize(a.ScheduledInterview, JsonOptions)
    };

    private static JobApplication FromApplicationRow(ApplicationRow r)
    {
        var app = new JobApplication(r.CandidateId, r.CandidateName, r.JobDescriptionId, r.JobTitle, r.FitScore, "system");
        RestoreIdentity(app, r.Id, r.CreatedAtUtc);
        var status = Enum.TryParse<ApplicationStatus>(r.Status, true, out var parsed) ? parsed : ApplicationStatus.Applied;
        var history = JsonSerializer.Deserialize<List<ApplicationStatusChange>>(r.HistoryJson, JsonOptions) ?? new();
        var interview = string.IsNullOrWhiteSpace(r.InterviewScheduleJson)
            ? null
            : JsonSerializer.Deserialize<InterviewSchedule>(r.InterviewScheduleJson, JsonOptions);
        app.RestoreState(status, r.RecruiterNotes, r.UpdatedAtUtc, history, interview);
        return app;
    }

    private static RecruiterCandidateReview FromReviewRow(RecruiterReviewRow r)
    {
        var review = new RecruiterCandidateReview(r.CandidateId);
        var tags = JsonSerializer.Deserialize<List<string>>(r.TagsJson, JsonOptions) ?? new();
        var notes = JsonSerializer.Deserialize<List<RecruiterNote>>(r.NotesJson, JsonOptions) ?? new();
        review.RestoreState(r.StarRating, tags, notes, r.UpdatedAtUtc);
        return review;
    }

    private static JobDescriptionRow ToJobRow(JobDescription j) => new()
    {
        Id = j.Id,
        CreatedAtUtc = j.CreatedAtUtc,
        Title = j.Title,
        Department = j.Department,
        RawText = j.RawText,
        MinYearsExperience = j.MinYearsExperience,
        BlobPath = j.BlobPath,
        RequiredSkillsJson = JsonSerializer.Serialize(j.RequiredSkills.Select(s => new SkillData(s.Name, s.Category, s.YearsOfExperience)), JsonOptions),
        PreferredSkillsJson = JsonSerializer.Serialize(j.PreferredSkills.Select(s => new SkillData(s.Name, s.Category, s.YearsOfExperience)), JsonOptions),
        IsOpen = j.IsOpen
    };

    private static JobDescription FromJobRow(JobDescriptionRow r)
    {
        var j = new JobDescription(r.Title, r.RawText, r.Department, r.MinYearsExperience);
        RestoreIdentity(j, r.Id, r.CreatedAtUtc);
        j.SetBlobPath(r.BlobPath);
        j.SetOpen(r.IsOpen);

        foreach (var s in JsonSerializer.Deserialize<List<SkillData>>(r.RequiredSkillsJson, JsonOptions) ?? new())
        {
            j.AddRequiredSkill(new Skill(s.Name, s.Category, s.YearsOfExperience));
        }

        foreach (var s in JsonSerializer.Deserialize<List<SkillData>>(r.PreferredSkillsJson, JsonOptions) ?? new())
        {
            j.AddPreferredSkill(new Skill(s.Name, s.Category, s.YearsOfExperience));
        }

        return j;
    }

    private static EvaluationRow ToEvaluationRow(CandidateEvaluation e) => new()
    {
        Id = e.Id,
        CreatedAtUtc = e.CreatedAtUtc,
        CandidateId = e.CandidateId,
        CandidateName = e.CandidateName,
        JobDescriptionId = e.JobDescriptionId,
        FitScore = e.FitScore.Value,
        Summary = e.Summary,
        Reasoning = e.Reasoning,
        ReviewerApproved = e.ReviewerApproved,
        ReviewerNotes = e.ReviewerNotes,
        MatchedSkillsJson = JsonSerializer.Serialize(e.MatchedSkills, JsonOptions),
        SkillGapsJson = JsonSerializer.Serialize(e.SkillGaps.Select(g => new SkillGapData(g.SkillName, g.Required, g.Severity)), JsonOptions),
        CitationsJson = JsonSerializer.Serialize(e.Citations.Select(c => new CitationData(c.SourceId, c.SourceName, c.Snippet, c.Score)), JsonOptions)
    };

    private static CandidateEvaluation FromEvaluationRow(EvaluationRow r)
    {
        var e = new CandidateEvaluation(r.CandidateId, r.CandidateName, r.JobDescriptionId, new FitScore(r.FitScore));
        RestoreIdentity(e, r.Id, r.CreatedAtUtc);
        e.SetNarrative(r.Summary, r.Reasoning);
        e.ApplyReview(r.ReviewerApproved, r.ReviewerNotes);

        foreach (var m in JsonSerializer.Deserialize<List<string>>(r.MatchedSkillsJson, JsonOptions) ?? new())
        {
            e.AddMatchedSkill(m);
        }

        foreach (var g in JsonSerializer.Deserialize<List<SkillGapData>>(r.SkillGapsJson, JsonOptions) ?? new())
        {
            e.AddSkillGap(new SkillGap(g.SkillName, g.Required, g.Severity));
        }

        foreach (var c in JsonSerializer.Deserialize<List<CitationData>>(r.CitationsJson, JsonOptions) ?? new())
        {
            e.AddCitation(new Citation(c.SourceId, c.SourceName, c.Snippet, c.Score));
        }

        return e;
    }

    private static InterviewKitRow ToInterviewKitRow(InterviewKit k) => new()
    {
        Id = k.Id,
        CreatedAtUtc = k.CreatedAtUtc,
        CandidateId = k.CandidateId,
        JobDescriptionId = k.JobDescriptionId,
        QuestionsJson = JsonSerializer.Serialize(k.Questions, JsonOptions)
    };

    private static InterviewKit FromInterviewKitRow(InterviewKitRow r)
    {
        var kit = new InterviewKit(r.CandidateId, r.JobDescriptionId);
        RestoreIdentity(kit, r.Id, r.CreatedAtUtc);
        var questions = JsonSerializer.Deserialize<List<InterviewQuestion>>(r.QuestionsJson, JsonOptions) ?? new();
        kit.AddRange(questions);
        return kit;
    }

    private static RankingRow ToRankingRow(CandidateRanking r) => new()
    {
        JobDescriptionId = r.JobDescriptionId,
        Id = r.Id,
        CreatedAtUtc = r.CreatedAtUtc,
        JobTitle = r.JobTitle,
        ReviewerApproved = r.ReviewerApproved,
        CandidatesJson = JsonSerializer.Serialize(
            r.Candidates.Select(c => new RankedCandidateData(c.CandidateId, c.CandidateName, c.Rank, c.Score.Value, c.Recommendation, c.Justification)),
            JsonOptions)
    };

    private static CandidateRanking FromRankingRow(RankingRow r)
    {
        var ranking = new CandidateRanking(r.JobDescriptionId, r.JobTitle);
        RestoreIdentity(ranking, r.Id, r.CreatedAtUtc);
        ranking.MarkReviewed(r.ReviewerApproved);

        var items = JsonSerializer.Deserialize<List<RankedCandidateData>>(r.CandidatesJson, JsonOptions) ?? new();
        ranking.SetCandidates(items.Select(c => new RankedCandidate
        {
            CandidateId = c.CandidateId,
            CandidateName = c.CandidateName,
            Rank = c.Rank,
            Score = new FitScore(c.Score),
            Recommendation = c.Recommendation,
            Justification = c.Justification
        }));
        return ranking;
    }

    private sealed record SkillData(string Name, SkillCategory Category, int? YearsOfExperience, SkillProficiency Proficiency = SkillProficiency.Intermediate);
    private sealed record SkillGapData(string SkillName, bool Required, double Severity);
    private sealed record CitationData(string SourceId, string SourceName, string Snippet, double Score);
    private sealed record RankedCandidateData(Guid CandidateId, string CandidateName, int Rank, double Score, RecommendationLevel Recommendation, string Justification);
}
