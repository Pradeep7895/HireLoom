using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Recruitment.Infrastructure.Persistence.Sqlite;

/// <summary>
/// EF Core SQLite database backing local durable storage for users, candidates, resumes,
/// job descriptions, evaluations, interview kits, rankings, embeddings and audit entries.
/// Uses flat persistence rows with JSON payloads so the Domain layer stays completely free
/// of ORM dependencies and attributes.
/// </summary>
public class RecruitmentDbContext : DbContext
{
    public RecruitmentDbContext(DbContextOptions<RecruitmentDbContext> options) : base(options)
    {
    }

    public DbSet<UserRow> Users => Set<UserRow>();
    public DbSet<CandidateRow> Candidates => Set<CandidateRow>();
    public DbSet<ResumeRow> Resumes => Set<ResumeRow>();
    public DbSet<JobDescriptionRow> JobDescriptions => Set<JobDescriptionRow>();
    public DbSet<ApplicationRow> Applications => Set<ApplicationRow>();
    public DbSet<SavedJobRow> SavedJobs => Set<SavedJobRow>();
    public DbSet<RecruiterReviewRow> RecruiterReviews => Set<RecruiterReviewRow>();
    public DbSet<EvaluationRow> Evaluations => Set<EvaluationRow>();
    public DbSet<InterviewKitRow> InterviewKits => Set<InterviewKitRow>();
    public DbSet<RankingRow> Rankings => Set<RankingRow>();
    public DbSet<VectorRecordRow> VectorRecords => Set<VectorRecordRow>();
    public DbSet<AuditEntryRow> AuditEntries => Set<AuditEntryRow>();
    public DbSet<AiUsageLogRow> AiUsageLogs => Set<AiUsageLogRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<UserRow>(e =>
        {
            e.ToTable("Users");
            e.HasKey(x => x.Username);
        });

        modelBuilder.Entity<CandidateRow>(e =>
        {
            e.ToTable("Candidates");
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<ResumeRow>(e =>
        {
            e.ToTable("Resumes");
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<JobDescriptionRow>(e =>
        {
            e.ToTable("JobDescriptions");
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<ApplicationRow>(e =>
        {
            e.ToTable("Applications");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.CandidateId, x.JobDescriptionId }).IsUnique();
            e.HasIndex(x => x.JobDescriptionId);
        });

        modelBuilder.Entity<SavedJobRow>(e =>
        {
            e.ToTable("SavedJobs");
            e.HasKey(x => new { x.CandidateId, x.JobDescriptionId });
        });

        modelBuilder.Entity<RecruiterReviewRow>(e =>
        {
            e.ToTable("RecruiterReviews");
            e.HasKey(x => x.CandidateId);
        });

        modelBuilder.Entity<EvaluationRow>(e =>
        {
            e.ToTable("Evaluations");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.JobDescriptionId);
        });

        modelBuilder.Entity<InterviewKitRow>(e =>
        {
            e.ToTable("InterviewKits");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.JobDescriptionId);
        });

        modelBuilder.Entity<RankingRow>(e =>
        {
            e.ToTable("Rankings");
            e.HasKey(x => x.JobDescriptionId);
        });

        modelBuilder.Entity<VectorRecordRow>(e =>
        {
            e.ToTable("VectorRecords");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Category);
        });

        modelBuilder.Entity<AuditEntryRow>(e =>
        {
            e.ToTable("AuditEntries");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.TimestampUtc);
        });

        modelBuilder.Entity<AiUsageLogRow>(e =>
        {
            e.ToTable("AiUsageLogs");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.TimestampUtc);
        });
    }

    public static void EnsureDataDirectoryExists(string connectionString)
    {
        var csb = new SqliteConnectionStringBuilder(connectionString);
        if (string.IsNullOrWhiteSpace(csb.DataSource) || csb.DataSource == ":memory:")
        {
            return;
        }

        var fullPath = Path.GetFullPath(csb.DataSource);
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }
    }

    /// <summary>
    /// Idempotently creates new tables and columns on an existing SQLite database so local
    /// data survives upgrades without dropping the file.
    /// </summary>
    public static async Task EnsureSchemaUpgradedAsync(RecruitmentDbContext db, CancellationToken ct = default)
    {
        await db.Database.EnsureCreatedAsync(ct);

        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "Applications" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_Applications" PRIMARY KEY,
                "CreatedAtUtc" TEXT NOT NULL,
                "UpdatedAtUtc" TEXT NOT NULL,
                "CandidateId" TEXT NOT NULL,
                "CandidateName" TEXT NOT NULL,
                "JobDescriptionId" TEXT NOT NULL,
                "JobTitle" TEXT NOT NULL,
                "Status" TEXT NOT NULL,
                "FitScore" REAL NOT NULL,
                "RecruiterNotes" TEXT NULL,
                "HistoryJson" TEXT NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_Applications_CandidateId_JobDescriptionId" ON "Applications" ("CandidateId", "JobDescriptionId");
            CREATE INDEX IF NOT EXISTS "IX_Applications_JobDescriptionId" ON "Applications" ("JobDescriptionId");
            """, ct);

        await AddColumnIfMissingAsync(db, "Candidates", "Headline", "TEXT NULL", ct);
        await AddColumnIfMissingAsync(db, "Candidates", "SocialLinksJson", "TEXT NOT NULL DEFAULT '{}'", ct);
        await AddColumnIfMissingAsync(db, "Candidates", "JobPreferencesJson", "TEXT NOT NULL DEFAULT '{}'", ct);
        await AddColumnIfMissingAsync(db, "Resumes", "IsActive", "INTEGER NOT NULL DEFAULT 1", ct);
        await AddColumnIfMissingAsync(db, "JobDescriptions", "IsOpen", "INTEGER NOT NULL DEFAULT 1", ct);
        await AddColumnIfMissingAsync(db, "Users", "IsDisabled", "INTEGER NOT NULL DEFAULT 0", ct);
        await AddColumnIfMissingAsync(db, "Applications", "InterviewScheduleJson", "TEXT NULL", ct);

        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "SavedJobs" (
                "CandidateId" TEXT NOT NULL,
                "JobDescriptionId" TEXT NOT NULL,
                "SavedAtUtc" TEXT NOT NULL,
                CONSTRAINT "PK_SavedJobs" PRIMARY KEY ("CandidateId", "JobDescriptionId")
            );
            CREATE TABLE IF NOT EXISTS "RecruiterReviews" (
                "CandidateId" TEXT NOT NULL CONSTRAINT "PK_RecruiterReviews" PRIMARY KEY,
                "StarRating" INTEGER NOT NULL DEFAULT 0,
                "TagsJson" TEXT NOT NULL DEFAULT '[]',
                "NotesJson" TEXT NOT NULL DEFAULT '[]',
                "UpdatedAtUtc" TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS "AiUsageLogs" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_AiUsageLogs" PRIMARY KEY,
                "TimestampUtc" INTEGER NOT NULL,
                "Feature" TEXT NOT NULL,
                "Model" TEXT NOT NULL,
                "DurationMs" INTEGER NOT NULL,
                "Success" INTEGER NOT NULL,
                "UsedFallback" INTEGER NOT NULL,
                "ErrorSnippet" TEXT NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_AiUsageLogs_TimestampUtc" ON "AiUsageLogs" ("TimestampUtc");
            """, ct);
    }

    private static async Task AddColumnIfMissingAsync(RecruitmentDbContext db, string table, string column, string definition, CancellationToken ct)
    {
        var connection = db.Database.GetDbConnection();
        var shouldClose = connection.State != System.Data.ConnectionState.Open;
        if (shouldClose)
        {
            await connection.OpenAsync(ct);
        }

        try
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = $"PRAGMA table_info(\"{table}\");";
            using (var reader = await cmd.ExecuteReaderAsync(ct))
            {
                while (await reader.ReadAsync(ct))
                {
                    if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }
                }
            }

            // Execute directly via ADO.NET so EF's ExecuteSqlRaw string.Format parser doesn't choke on DEFAULT '{}'.
            using var alter = connection.CreateCommand();
            alter.CommandText = $"ALTER TABLE \"{table}\" ADD COLUMN \"{column}\" {definition};";
            await alter.ExecuteNonQueryAsync(ct);
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync();
            }
        }
    }
}

public sealed class UserRow
{
    public string Username { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string RolesJson { get; set; } = "[]";
    public Guid? CandidateId { get; set; }
    public bool IsDisabled { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class CandidateRow
{
    public Guid Id { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? Location { get; set; }
    public string? Headline { get; set; }
    public double TotalYearsExperience { get; set; }
    public string SkillsJson { get; set; } = "[]";
    public string ExperiencesJson { get; set; } = "[]";
    public string EducationJson { get; set; } = "[]";
    public string CertificationsJson { get; set; } = "[]";
    public string SocialLinksJson { get; set; } = "{}";
    public string JobPreferencesJson { get; set; } = "{}";
}

public sealed class ResumeRow
{
    public Guid Id { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public Guid? CandidateId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string BlobPath { get; set; } = string.Empty;
    public string? RawText { get; set; }
    public string Status { get; set; } = "Uploaded";
    public string? FailureReason { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class JobDescriptionRow
{
    public Guid Id { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Department { get; set; }
    public string RawText { get; set; } = string.Empty;
    public double MinYearsExperience { get; set; }
    public string BlobPath { get; set; } = string.Empty;
    public string RequiredSkillsJson { get; set; } = "[]";
    public string PreferredSkillsJson { get; set; } = "[]";
    public bool IsOpen { get; set; } = true;
}

public sealed class ApplicationRow
{
    public Guid Id { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public Guid CandidateId { get; set; }
    public string CandidateName { get; set; } = string.Empty;
    public Guid JobDescriptionId { get; set; }
    public string JobTitle { get; set; } = string.Empty;
    public string Status { get; set; } = "Applied";
    public double FitScore { get; set; }
    public string? RecruiterNotes { get; set; }
    public string HistoryJson { get; set; } = "[]";
    public string? InterviewScheduleJson { get; set; }
}

public sealed class SavedJobRow
{
    public Guid CandidateId { get; set; }
    public Guid JobDescriptionId { get; set; }
    public DateTimeOffset SavedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class RecruiterReviewRow
{
    public Guid CandidateId { get; set; }
    public int StarRating { get; set; }
    public string TagsJson { get; set; } = "[]";
    public string NotesJson { get; set; } = "[]";
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class EvaluationRow
{
    public Guid Id { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public Guid CandidateId { get; set; }
    public string CandidateName { get; set; } = string.Empty;
    public Guid JobDescriptionId { get; set; }
    public double FitScore { get; set; }
    public string Summary { get; set; } = string.Empty;
    public string Reasoning { get; set; } = string.Empty;
    public bool ReviewerApproved { get; set; }
    public string? ReviewerNotes { get; set; }
    public string MatchedSkillsJson { get; set; } = "[]";
    public string SkillGapsJson { get; set; } = "[]";
    public string CitationsJson { get; set; } = "[]";
}

public sealed class InterviewKitRow
{
    public Guid Id { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public Guid CandidateId { get; set; }
    public Guid JobDescriptionId { get; set; }
    public string QuestionsJson { get; set; } = "[]";
}

public sealed class RankingRow
{
    public Guid JobDescriptionId { get; set; }
    public Guid Id { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string JobTitle { get; set; } = string.Empty;
    public bool ReviewerApproved { get; set; }
    public string CandidatesJson { get; set; } = "[]";
}

public sealed class VectorRecordRow
{
    public string Id { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string SourceName { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public byte[] EmbeddingBytes { get; set; } = Array.Empty<byte>();
    public string MetadataJson { get; set; } = "{}";
}

public sealed class AuditEntryRow
{
    public Guid Id { get; set; }
    public long TimestampUtc { get; set; }
    public string Actor { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string? EntityId { get; set; }
    public string? Details { get; set; }
}

public sealed class AiUsageLogRow
{
    public Guid Id { get; set; }
    public long TimestampUtc { get; set; }
    public string Feature { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public long DurationMs { get; set; }
    public bool Success { get; set; }
    public bool UsedFallback { get; set; }
    public string? ErrorSnippet { get; set; }
}
