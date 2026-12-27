using System.Collections.Concurrent;

namespace Recruitment.Api.Auth;

/// <summary>An application account. Candidates may be linked to a parsed candidate profile.</summary>
public class AppUser
{
    public required string Username { get; init; }
    public string PasswordHash { get; set; } = string.Empty;
    public required string DisplayName { get; init; }
    public required string[] Roles { get; set; }
    public string? Email { get; init; }

    /// <summary>When true, the user cannot sign in until re-enabled by an administrator.</summary>
    public bool IsDisabled { get; set; }

    public DateTimeOffset CreatedAtUtc { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>Set once a candidate uploads their own resume, linking account → parsed profile.</summary>
    public Guid? CandidateId { get; set; }
}

/// <summary>Account store backing the JWT login flow and admin user directory.</summary>
public interface IUserStore
{
    Task<AppUser?> FindAsync(string username, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AppUser>> ListAllAsync(CancellationToken cancellationToken = default);
    Task<(bool Success, AppUser? User)> TryRegisterCandidateAsync(string username, string password, string displayName, string? email, CancellationToken cancellationToken = default);
    Task<(bool Success, AppUser? User)> TryRegisterStaffAsync(string username, string password, string displayName, string? email, string[] roles, CancellationToken cancellationToken = default);
    Task LinkCandidateAsync(string username, Guid candidateId, CancellationToken cancellationToken = default);
    Task UnlinkCandidateAsync(string username, CancellationToken cancellationToken = default);
    Task<bool> UpdatePasswordAsync(string username, string newPasswordHash, CancellationToken cancellationToken = default);
    Task<bool> UpdateRolesAsync(string username, string[] roles, CancellationToken cancellationToken = default);
    Task<bool> SetDisabledAsync(string username, bool isDisabled, CancellationToken cancellationToken = default);
}

/// <summary>
/// In-memory account store used only when Cosmos DB is not configured (e.g. local development
/// without Azure credentials). Contains no seeded/demo accounts — register through the API to create
/// accounts. See <see cref="Recruitment.Api.Auth.CosmosUserStore"/> for the durable, production implementation.
/// </summary>
public class InMemoryUserStore : IUserStore
{
    private readonly ConcurrentDictionary<string, AppUser> _users = new(StringComparer.OrdinalIgnoreCase);

    public Task<AppUser?> FindAsync(string username, CancellationToken cancellationToken = default) =>
        Task.FromResult(_users.TryGetValue(username, out var user) ? user : null);

    public Task<IReadOnlyList<AppUser>> ListAllAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<AppUser>>(_users.Values.OrderBy(u => u.Username).ToList());

    public Task<(bool Success, AppUser? User)> TryRegisterCandidateAsync(string username, string password, string displayName, string? email, CancellationToken cancellationToken = default)
    {
        var user = new AppUser
        {
            Username = username,
            PasswordHash = PasswordHasher.Hash(password),
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? username : displayName,
            Email = email,
            Roles = new[] { RecruitmentRoles.Candidate }
        };

        var added = _users.TryAdd(username, user);
        return Task.FromResult((added, added ? user : null));
    }

    /// <summary>Creates a Recruiter/Administrator account. Only callable by an existing administrator.</summary>
    public Task<(bool Success, AppUser? User)> TryRegisterStaffAsync(string username, string password, string displayName, string? email, string[] roles, CancellationToken cancellationToken = default)
    {
        var user = new AppUser
        {
            Username = username,
            PasswordHash = PasswordHasher.Hash(password),
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? username : displayName,
            Email = email,
            Roles = roles
        };

        var added = _users.TryAdd(username, user);
        return Task.FromResult((added, added ? user : null));
    }

    public Task LinkCandidateAsync(string username, Guid candidateId, CancellationToken cancellationToken = default)
    {
        if (_users.TryGetValue(username, out var user))
        {
            user.CandidateId = candidateId;
        }

        return Task.CompletedTask;
    }

    public Task UnlinkCandidateAsync(string username, CancellationToken cancellationToken = default)
    {
        if (_users.TryGetValue(username, out var user))
        {
            user.CandidateId = null;
        }

        return Task.CompletedTask;
    }

    public Task<bool> UpdatePasswordAsync(string username, string newPasswordHash, CancellationToken cancellationToken = default)
    {
        if (_users.TryGetValue(username, out var user))
        {
            user.PasswordHash = newPasswordHash;
            return Task.FromResult(true);
        }

        return Task.FromResult(false);
    }

    public Task<bool> UpdateRolesAsync(string username, string[] roles, CancellationToken cancellationToken = default)
    {
        if (_users.TryGetValue(username, out var user))
        {
            user.Roles = roles;
            return Task.FromResult(true);
        }

        return Task.FromResult(false);
    }

    public Task<bool> SetDisabledAsync(string username, bool isDisabled, CancellationToken cancellationToken = default)
    {
        if (_users.TryGetValue(username, out var user))
        {
            user.IsDisabled = isDisabled;
            return Task.FromResult(true);
        }

        return Task.FromResult(false);
    }
}
