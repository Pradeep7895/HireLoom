using Recruitment.Application.DTOs;
using Recruitment.Domain.Entities;

namespace Recruitment.Application.Abstractions.Audit;

/// <summary>Persists an auditable trail of recruiter actions, evaluations and AI activity.</summary>
public interface IAuditLogger
{
    Task LogAsync(AuditEntry entry, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AuditEntry>> GetRecentAsync(int count = 100, CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<AuditEntry> Items, int TotalCount, int FailureCount)> QueryAsync(
        AuditQueryDto query,
        CancellationToken cancellationToken = default);

    Task<AuditFacetsDto> GetFacetsAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AuditEntry>> GetTraceAsync(
        string? entityType,
        string? entityId,
        string? actor,
        CancellationToken cancellationToken = default);
}
