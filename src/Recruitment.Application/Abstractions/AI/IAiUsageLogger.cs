using Recruitment.Application.DTOs;

namespace Recruitment.Application.Abstractions.AI;

/// <summary>Captures lightweight telemetry for every LLM invocation (never logs API keys or raw secrets).</summary>
public interface IAiUsageLogger
{
    Task LogAsync(AiUsageEntryDto entry, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AiUsageEntryDto>> GetRecentAsync(int count = 50, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AiUsageEntryDto>> GetAllAsync(CancellationToken cancellationToken = default);
}
