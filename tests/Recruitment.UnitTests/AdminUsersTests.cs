using Microsoft.EntityFrameworkCore;
using Recruitment.Application.DTOs;
using Recruitment.Infrastructure.Persistence.Sqlite;
using Xunit;

namespace Recruitment.UnitTests;

public class AdminUsersTests : IDisposable
{
    private readonly string _dbPath;
    private readonly TestDbFactory _factory;

    public AdminUsersTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"ira_users_{Guid.NewGuid():N}.db");
        var options = new DbContextOptionsBuilder<RecruitmentDbContext>()
            .UseSqlite($"Data Source={_dbPath};Pooling=False")
            .Options;
        _factory = new TestDbFactory(options);
    }

    [Fact]
    public async Task SqliteSchemaUpgrade_AddsIsDisabledColumnIdempotentlyAndPersists()
    {
        await using (var db = _factory.CreateDbContext())
        {
            await RecruitmentDbContext.EnsureSchemaUpgradedAsync(db);
            // Calling twice must be idempotent
            await RecruitmentDbContext.EnsureSchemaUpgradedAsync(db);

            db.Users.Add(new UserRow
            {
                Username = "rec1",
                PasswordHash = "hash",
                DisplayName = "Recruiter One",
                Email = "rec1@test.local",
                RolesJson = "[\"Recruiter\"]",
                IsDisabled = false
            });
            await db.SaveChangesAsync();
        }

        await using (var db = _factory.CreateDbContext())
        {
            var user = await db.Users.FirstAsync(u => u.Username == "rec1");
            Assert.False(user.IsDisabled);
            user.IsDisabled = true;
            user.RolesJson = "[\"Recruiter\",\"RecruitmentAdministrator\"]";
            await db.SaveChangesAsync();
        }

        await using (var db = _factory.CreateDbContext())
        {
            var reloaded = await db.Users.AsNoTracking().FirstAsync(u => u.Username == "rec1");
            Assert.True(reloaded.IsDisabled);
            Assert.Contains("RecruitmentAdministrator", reloaded.RolesJson);
        }
    }

    [Fact]
    public void AuditActionClassifier_BadgesSecurityAndGdprEvents()
    {
        Assert.Equal("bg-danger", AuditActionClassifier.BadgeClass("LoginFailed"));
        Assert.Equal("bg-danger", AuditActionClassifier.BadgeClass("CandidateProfileDeleted"));
        Assert.Equal("bg-warning text-dark", AuditActionClassifier.BadgeClass("CandidateDataExported"));
        Assert.Equal("bg-primary", AuditActionClassifier.BadgeClass("UserRolesUpdated"));
        Assert.Equal("bg-primary", AuditActionClassifier.BadgeClass("PasswordChanged"));
        Assert.True(AuditActionClassifier.IsFailure("LoginFailed"));
    }

    public void Dispose()
    {
        try { if (File.Exists(_dbPath)) File.Delete(_dbPath); } catch { }
    }

    private sealed class TestDbFactory : IDbContextFactory<RecruitmentDbContext>
    {
        private readonly DbContextOptions<RecruitmentDbContext> _options;
        public TestDbFactory(DbContextOptions<RecruitmentDbContext> options) => _options = options;
        public RecruitmentDbContext CreateDbContext() => new(_options);
    }
}
