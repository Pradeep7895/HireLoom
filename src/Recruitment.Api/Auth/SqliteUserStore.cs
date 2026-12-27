using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Recruitment.Infrastructure.Persistence.Sqlite;

namespace Recruitment.Api.Auth;

/// <summary>
/// Durable SQLite implementation of <see cref="IUserStore"/> for local development without Azure Cosmos DB.
/// Persists registration, login, roles and linked candidate profiles across restarts.
/// </summary>
public class SqliteUserStore : IUserStore
{
    private readonly IDbContextFactory<RecruitmentDbContext> _dbFactory;

    public SqliteUserStore(IDbContextFactory<RecruitmentDbContext> dbFactory) => _dbFactory = dbFactory;

    public async Task<AppUser?> FindAsync(string username, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return null;
        }

        var key = Normalize(username);
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var row = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Username == key, cancellationToken);
        return row is null ? null : ToAppUser(row);
    }

    public async Task<IReadOnlyList<AppUser>> ListAllAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var rows = await db.Users.AsNoTracking().OrderBy(x => x.Username).ToListAsync(cancellationToken);
        return rows.Select(ToAppUser).ToList();
    }

    public Task<(bool Success, AppUser? User)> TryRegisterCandidateAsync(
        string username, string password, string displayName, string? email, CancellationToken cancellationToken = default)
        => RegisterAsync(username, password, displayName, email, new[] { RecruitmentRoles.Candidate }, cancellationToken);

    public Task<(bool Success, AppUser? User)> TryRegisterStaffAsync(
        string username, string password, string displayName, string? email, string[] roles, CancellationToken cancellationToken = default)
        => RegisterAsync(username, password, displayName, email, roles, cancellationToken);

    public async Task LinkCandidateAsync(string username, Guid candidateId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return;
        }

        var key = Normalize(username);
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var row = await db.Users.FirstOrDefaultAsync(x => x.Username == key, cancellationToken);
        if (row is not null)
        {
            row.CandidateId = candidateId;
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task UnlinkCandidateAsync(string username, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return;
        }

        var key = Normalize(username);
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var row = await db.Users.FirstOrDefaultAsync(x => x.Username == key, cancellationToken);
        if (row is not null)
        {
            row.CandidateId = null;
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<bool> UpdatePasswordAsync(string username, string newPasswordHash, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return false;
        }

        var key = Normalize(username);
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var row = await db.Users.FirstOrDefaultAsync(x => x.Username == key, cancellationToken);
        if (row is null)
        {
            return false;
        }

        row.PasswordHash = newPasswordHash;
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> UpdateRolesAsync(string username, string[] roles, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username)) return false;
        var key = Normalize(username);
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var row = await db.Users.FirstOrDefaultAsync(x => x.Username == key, cancellationToken);
        if (row is null) return false;

        row.RolesJson = JsonSerializer.Serialize(roles);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> SetDisabledAsync(string username, bool isDisabled, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username)) return false;
        var key = Normalize(username);
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var row = await db.Users.FirstOrDefaultAsync(x => x.Username == key, cancellationToken);
        if (row is null) return false;

        row.IsDisabled = isDisabled;
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task<(bool Success, AppUser? User)> RegisterAsync(
        string username, string password, string displayName, string? email, string[] roles, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            return (false, null);
        }

        var key = Normalize(username);
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        if (await db.Users.AnyAsync(x => x.Username == key, cancellationToken))
        {
            return (false, null);
        }

        var row = new UserRow
        {
            Username = key,
            PasswordHash = PasswordHasher.Hash(password),
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? username : displayName,
            Email = email,
            RolesJson = JsonSerializer.Serialize(roles)
        };

        db.Users.Add(row);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return (false, null);
        }

        return (true, ToAppUser(row));
    }

    private static string Normalize(string username) => username.Trim().ToLowerInvariant();

    private static AppUser ToAppUser(UserRow row) => new()
    {
        Username = row.Username,
        PasswordHash = row.PasswordHash,
        DisplayName = row.DisplayName,
        Email = row.Email,
        Roles = JsonSerializer.Deserialize<string[]>(row.RolesJson) ?? Array.Empty<string>(),
        CandidateId = row.CandidateId,
        IsDisabled = row.IsDisabled,
        CreatedAtUtc = row.CreatedAtUtc
    };
}
