using Recruitment.Infrastructure.Configuration;
using Recruitment.Infrastructure.Persistence;
using Microsoft.Extensions.Logging;

namespace Recruitment.Api.Auth;

/// <summary>
/// Cosmos DB document for an application user account. Stored in the "Users" container
/// of the "RecruitmentDB" database. Partition key is <see cref="username"/> — see
/// <see cref="CosmosDbService.InitializeAsync"/> for the reasoning.
/// </summary>
public class CosmosUserRecord
{
    /// <summary>Document id — the normalized (lower-case, trimmed) username, so lookups are single-partition point reads.</summary>
    public string id { get; set; } = string.Empty;

    /// <summary>Stable internal identity for the account, independent of username, for cross-referencing (audit, etc.).</summary>
    public string userId { get; set; } = Guid.NewGuid().ToString();

    /// <summary>Partition key value — normalized username.</summary>
    public string username { get; set; } = string.Empty;

    public string name { get; set; } = string.Empty;

    public string? email { get; set; }

    public string passwordHash { get; set; } = string.Empty;

    public string createdDate { get; set; } = DateTime.UtcNow.ToString("o");

    public string[] roles { get; set; } = Array.Empty<string>();

    public string status { get; set; } = "Active";

    /// <summary>Set once the account is linked to a parsed resume/candidate profile.</summary>
    public Guid? candidateId { get; set; }
}

/// <summary>
/// Durable account store backed by Azure Cosmos DB. Replaces <see cref="InMemoryUserStore"/>
/// in any environment where Cosmos DB is configured, so registration, login and profile data
/// survive application restarts, redeploys and session expiry.
/// </summary>
public class CosmosUserStore : IUserStore
{
    private readonly ICosmosDbService _cosmos;
    private readonly string _containerName;
    private readonly ILogger<CosmosUserStore> _logger;

    public CosmosUserStore(ICosmosDbService cosmos, CosmosDbOptions options, ILogger<CosmosUserStore> logger)
    {
        _cosmos = cosmos ?? throw new ArgumentNullException(nameof(cosmos));
        _containerName = options?.UsersContainerName ?? throw new ArgumentNullException(nameof(options));
        _logger = logger;
    }

    public async Task<AppUser?> FindAsync(string username, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return null;
        }

        var record = await _cosmos.GetItemAsync<CosmosUserRecord>(_containerName, Normalize(username), Normalize(username), cancellationToken);
        return record is null ? null : ToAppUser(record);
    }

    public async Task<IReadOnlyList<AppUser>> ListAllAsync(CancellationToken cancellationToken = default)
    {
        var query = new Microsoft.Azure.Cosmos.QueryDefinition("SELECT * FROM c");
        var records = await _cosmos.QueryItemsAsync<CosmosUserRecord>(_containerName, query, cancellationToken);
        return records.OrderBy(r => r.username).Select(ToAppUser).ToList();
    }

    public async Task<(bool Success, AppUser? User)> TryRegisterCandidateAsync(
        string username, string password, string displayName, string? email, CancellationToken cancellationToken = default)
        => await RegisterAsync(username, password, displayName, email, new[] { RecruitmentRoles.Candidate }, cancellationToken);

    /// <summary>Creates a Recruiter/Administrator account. Only callable by an existing administrator.</summary>
    public async Task<(bool Success, AppUser? User)> TryRegisterStaffAsync(
        string username, string password, string displayName, string? email, string[] roles, CancellationToken cancellationToken = default)
        => await RegisterAsync(username, password, displayName, email, roles, cancellationToken);

    public async Task LinkCandidateAsync(string username, Guid candidateId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return;
        }

        var key = Normalize(username);
        var record = await _cosmos.GetItemAsync<CosmosUserRecord>(_containerName, key, key, cancellationToken);
        if (record is null)
        {
            _logger.LogWarning("LinkCandidate: no user record found for '{Username}'.", username);
            return;
        }

        record.candidateId = candidateId;
        await _cosmos.UpsertItemAsync(_containerName, record, key, cancellationToken);
    }

    public async Task UnlinkCandidateAsync(string username, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return;
        }

        var key = Normalize(username);
        var record = await _cosmos.GetItemAsync<CosmosUserRecord>(_containerName, key, key, cancellationToken);
        if (record is null)
        {
            return;
        }

        record.candidateId = null;
        await _cosmos.UpsertItemAsync(_containerName, record, key, cancellationToken);
    }

    public async Task<bool> UpdatePasswordAsync(string username, string newPasswordHash, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return false;
        }

        var key = Normalize(username);
        var record = await _cosmos.GetItemAsync<CosmosUserRecord>(_containerName, key, key, cancellationToken);
        if (record is null)
        {
            return false;
        }

        record.passwordHash = newPasswordHash;
        await _cosmos.UpsertItemAsync(_containerName, record, key, cancellationToken);
        return true;
    }

    public async Task<bool> UpdateRolesAsync(string username, string[] roles, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username)) return false;
        var key = Normalize(username);
        var record = await _cosmos.GetItemAsync<CosmosUserRecord>(_containerName, key, key, cancellationToken);
        if (record is null) return false;

        record.roles = roles;
        await _cosmos.UpsertItemAsync(_containerName, record, key, cancellationToken);
        return true;
    }

    public async Task<bool> SetDisabledAsync(string username, bool isDisabled, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username)) return false;
        var key = Normalize(username);
        var record = await _cosmos.GetItemAsync<CosmosUserRecord>(_containerName, key, key, cancellationToken);
        if (record is null) return false;

        record.status = isDisabled ? "Disabled" : "Active";
        await _cosmos.UpsertItemAsync(_containerName, record, key, cancellationToken);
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

        var existing = await _cosmos.GetItemAsync<CosmosUserRecord>(_containerName, key, key, cancellationToken);
        if (existing is not null)
        {
            return (false, null);
        }

        var record = new CosmosUserRecord
        {
            id = key,
            username = key,
            name = string.IsNullOrWhiteSpace(displayName) ? username : displayName,
            email = email,
            passwordHash = PasswordHasher.Hash(password),
            roles = roles,
        };

        try
        {
            await _cosmos.UpsertItemAsync(_containerName, record, key, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to persist new user '{Username}' to Cosmos DB.", username);
            return (false, null);
        }

        return (true, ToAppUser(record));
    }

    private static string Normalize(string username) => username.Trim().ToLowerInvariant();

    private static AppUser ToAppUser(CosmosUserRecord record) => new()
    {
        Username = record.username,
        PasswordHash = record.passwordHash,
        DisplayName = record.name,
        Email = record.email,
        Roles = record.roles,
        CandidateId = record.candidateId,
        IsDisabled = string.Equals(record.status, "Disabled", StringComparison.OrdinalIgnoreCase),
        CreatedAtUtc = DateTimeOffset.TryParse(record.createdDate, out var dt) ? dt : DateTimeOffset.UtcNow
    };
}
